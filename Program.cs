using TheatreFlow.Live.Models;
using TheatreFlow.Live.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSignalR();
builder.Services.AddSingleton<SqlTicketStore>();
builder.Services.AddSingleton<TicketEngine>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<TicketEngine>());
var app=builder.Build();
app.UseDefaultFiles();app.UseStaticFiles();
app.MapHub<LiveHub>("/hubs/live");
app.MapGet("/api/catalog",async (SqlTicketStore store,TicketEngine engine,CancellationToken ct)=>
{
    engine.CountRequest();var (movies,shows)=await store.Catalog(ct);return Results.Ok(new{movies,shows});
});
app.MapGet("/api/shows/{id}/seats",async (string id,SqlTicketStore store,TicketEngine engine,CancellationToken ct)=>
{
    engine.CountRequest();var seats=await store.Seats(id,ct);return seats is null?Results.NotFound():Results.Ok(seats);
});
app.MapGet("/api/metrics",async (TicketEngine engine,CancellationToken ct)=>Results.Ok(await engine.Snapshot(ct)));
app.MapGet("/api/bookings/{id}",async (string id,SqlTicketStore store,CancellationToken ct)=>
    await store.GetBooking(id,ct) is {} b?Results.Ok(b):Results.NotFound());
app.MapPost("/api/bookings/hold",async (SeatRequest request,TicketEngine engine,CancellationToken ct)=>
{
    engine.CountRequest();var (booking,error)=await engine.Hold(request,ct);
    return error is null?Results.Ok(booking):Results.BadRequest(new{error});
});
app.MapPost("/api/payments/demo",async (PaymentRequest request,TicketEngine engine,CancellationToken ct)=>
{
    engine.CountRequest();var (booking,error)=await engine.Pay(request,ct);
    return error is null?Results.Ok(booking):Results.BadRequest(new{error});
});
// Local demo only. Never expose reset to anonymous internet clients.
if(app.Environment.IsDevelopment())
app.MapPost("/api/demo/reset",async (TicketEngine engine,CancellationToken ct)=>
{await engine.Reset(ct);return Results.Ok(new{message="SQL demo reset"});});
app.Run();
