using Microsoft.AspNetCore.SignalR;
using TheatreFlow.Live.Models;

namespace TheatreFlow.Live.Services;

public sealed class TicketEngine(SqlTicketStore store,IHubContext<LiveHub> hub,ILogger<TicketEngine> logger) : BackgroundService
{
    private long _requests;
    private readonly object _gate=new();
    private readonly List<Activity> _activity=[];
    public void CountRequest()=>Interlocked.Increment(ref _requests);
    private void Log(string service,string message,string type)
    {
        lock(_gate){_activity.Add(new(Guid.NewGuid().ToString("N")[..8],DateTime.UtcNow,service,message,type));if(_activity.Count>100)_activity.RemoveAt(0);}
    }
    public async Task<object> Snapshot(CancellationToken ct)
    {
        var (confirmed,held,available,revenue)=await store.Metrics(ct);
        List<Activity> activity;lock(_gate)activity=_activity.TakeLast(40).Reverse().ToList();
        return new {requestCount=Interlocked.Read(ref _requests),confirmed,held,available,revenue,activity};
    }
    public async Task PublishMetrics(CancellationToken ct=default)=>await hub.Clients.All.SendAsync("metricsChanged",await Snapshot(ct),ct);
    public async Task Broadcast(string showId,string action,string route,CancellationToken ct=default)
    {
        await hub.Clients.All.SendAsync("seatsChanged",showId,ct);
        await hub.Clients.All.SendAsync("flow",new {action,route},ct);
        await PublishMetrics(ct);
    }
    public async Task<(Booking? booking,string? error)> Hold(SeatRequest req,CancellationToken ct)
    {
        var result=await store.Hold(req,ct);
        if(result.booking is not null){Log("Booking",$"Held {string.Join(", ",result.booking.Seats)} for {result.booking.Customer}","hold");await Broadcast(req.ShowId,"hold","Booking → SQL Server → Seat hold",ct);}
        return result;
    }
    public async Task<(Booking? booking,string? error)> Pay(PaymentRequest req,CancellationToken ct)
    {
        var result=await store.Pay(req,ct);
        if(result.booking is not null){Log("Payment",$"Demo payment {result.booking.Status}: {result.booking.Id}",result.booking.Status=="confirmed"?"success":"error");await Broadcast(result.booking.ShowId,result.booking.Status,"Payment → SQL Server outbox → Worker",ct);}
        return result;
    }
    public async Task Reset(CancellationToken ct)
    {
        await store.Reset(ct);
        var (_,shows)=await store.Catalog(ct);
        foreach(var show in shows)await hub.Clients.All.SendAsync("seatsChanged",show.Id,ct);
        Log("Database","Demo SQL bookings reset","info");await PublishMetrics(ct);
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while(await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    var expired=await store.Expire(stoppingToken);
                    foreach(var show in expired){Log("Inventory",$"Expired holds released: {show}","info");await hub.Clients.All.SendAsync("seatsChanged",show,stoppingToken);}
                    if(expired.Count>0)await PublishMetrics(stoppingToken);
                    foreach(var id in await store.ProcessOutbox(stoppingToken))
                    {
                        Log("Workers",$"Confirmation event processed for {id}","success");
                        await hub.Clients.All.SendAsync("flow",new{action="notification",route="SQL outbox → Workers → Customer"},stoppingToken);
                    }
                }
                catch(Exception ex) when(!stoppingToken.IsCancellationRequested){logger.LogError(ex,"SQL worker cycle failed");}
            }
        }
        catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){}
    }
}
