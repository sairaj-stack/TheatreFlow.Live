using System.Data;
using Microsoft.Data.SqlClient;
using TheatreFlow.Live.Models;

namespace TheatreFlow.Live.Services;

public sealed class SqlTicketStore(IConfiguration config)
{
    private SqlConnection Connect() => new(config.GetConnectionString("TheatreFlow") ?? throw new InvalidOperationException("Missing TheatreFlow connection string"));
    private static SqlCommand Command(SqlConnection cn, SqlTransaction? tx, string sql) => new(sql, cn, tx);
    private static void Param(SqlCommand cmd, string key, object? value) => cmd.Parameters.AddWithValue(key, value ?? DBNull.Value);
    private static Booking ReadBooking(SqlDataReader r, List<string> seats) => new(r.GetString(0),r.GetString(1),seats,r.GetString(2),r.GetInt32(3),r.GetString(4),r.GetDateTime(5),r.GetDateTime(6));

    public async Task<(List<Movie> movies,List<Show> shows)> Catalog(CancellationToken ct)
    {
        await using var cn=Connect(); await cn.OpenAsync(ct);
        var movies=new List<Movie>(); var shows=new List<Show>();
        await using(var c=Command(cn,null,"SELECT Id,Title,Genre,Duration,Rating,Poster,Color FROM dbo.Movies ORDER BY Id"))
        await using(var r=await c.ExecuteReaderAsync(ct)) while(await r.ReadAsync(ct)) movies.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetString(6)));
        await using(var c=Command(cn,null,"SELECT Id,MovieId,Theatre,Screen,[Time],Price FROM dbo.Shows ORDER BY Id"))
        await using(var r=await c.ExecuteReaderAsync(ct)) while(await r.ReadAsync(ct)) shows.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetInt32(5)));
        return (movies,shows);
    }
    public async Task<List<SeatView>?> Seats(string showId,CancellationToken ct)
    {
        await using var cn=Connect(); await cn.OpenAsync(ct);
        await using var c=Command(cn,null,@"SELECT s.SeatId, b.Id,b.Status FROM dbo.Seats s
OUTER APPLY (SELECT TOP 1 b.Id,b.Status FROM dbo.BookingSeats bs JOIN dbo.Bookings b ON b.Id=bs.BookingId
 WHERE bs.ShowId=s.ShowId AND bs.SeatId=s.SeatId AND (b.Status='confirmed' OR (b.Status='held' AND b.ExpiresAtUtc>SYSUTCDATETIME()))
 ORDER BY CASE WHEN b.Status='confirmed' THEN 0 ELSE 1 END) b WHERE s.ShowId=@show
ORDER BY LEFT(s.SeatId,1),TRY_CONVERT(int,SUBSTRING(s.SeatId,2,3))");Param(c,"@show",showId);
        var list=new List<SeatView>(); await using var r=await c.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct)) list.Add(new(r.GetString(0),r.IsDBNull(2)?"available":r.GetString(2)=="confirmed"?"booked":"held",r.IsDBNull(1)?null:r.GetString(1)));
        return list.Count==0?null:list;
    }
    public async Task<Booking?> GetBooking(string id,CancellationToken ct)
    {
        await using var cn=Connect();await cn.OpenAsync(ct);
        return await LoadBooking(cn,null,id,ct);
    }
    private static async Task<Booking?> LoadBooking(SqlConnection cn,SqlTransaction? tx,string id,CancellationToken ct)
    {
        Booking? b=null;
        await using(var c=Command(cn,tx,"SELECT Id,ShowId,Customer,Amount,Status,CreatedAtUtc,ExpiresAtUtc FROM dbo.Bookings WHERE Id=@id"))
        {Param(c,"@id",id);await using var r=await c.ExecuteReaderAsync(ct);if(await r.ReadAsync(ct))b=ReadBooking(r,[]);}
        if(b is null)return null;
        var seats=new List<string>();
        await using(var c=Command(cn,tx,"SELECT SeatId FROM dbo.BookingSeats WHERE BookingId=@id ORDER BY SeatId"))
        {Param(c,"@id",id);await using var r=await c.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))seats.Add(r.GetString(0));}
        return b with {Seats=seats};
    }
    private static async Task LockShow(SqlConnection cn,SqlTransaction tx,string showId,CancellationToken ct)
    {
        await using var cmd=Command(cn,tx,"DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource=@resource, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; SELECT @result;");
        Param(cmd,"@resource","TheatreFlow:Show:"+showId);
        if(Convert.ToInt32(await cmd.ExecuteScalarAsync(ct))<0)throw new TimeoutException("Seat inventory is busy. Please retry.");
    }
    public async Task<(Booking? booking,string? error)> Hold(SeatRequest req,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(req.Customer)||req.Customer.Length>80)return (null,"Enter your name (up to 80 characters).");
        var seats=(req.Seats??[]).Select(x=>(x??"").Trim().ToUpperInvariant()).Distinct().ToList();
        if(seats.Count is <1 or >8 || seats.Any(x=>x.Length<2 || x.Length>3))return(null,"Select between 1 and 8 valid seats.");
        await using var cn=Connect();await cn.OpenAsync(ct);await using var tx=(SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await LockShow(cn,tx,req.ShowId,ct);
        int? price=null;
        await using(var c=Command(cn,tx,"SELECT Price FROM dbo.Shows WHERE Id=@show")) {Param(c,"@show",req.ShowId);var v=await c.ExecuteScalarAsync(ct);if(v is not null)price=Convert.ToInt32(v);}
        if(price is null){await tx.RollbackAsync(ct);return(null,"Invalid show.");}
        foreach(var seat in seats)
        {
            await using var c=Command(cn,tx,@"SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM dbo.Seats WHERE ShowId=@show AND SeatId=@seat) OR EXISTS(
SELECT 1 FROM dbo.BookingSeats bs JOIN dbo.Bookings b ON b.Id=bs.BookingId
WHERE bs.ShowId=@show AND bs.SeatId=@seat AND (b.Status='confirmed' OR (b.Status='held' AND b.ExpiresAtUtc>SYSUTCDATETIME()))) THEN 1 ELSE 0 END");
            Param(c,"@show",req.ShowId);Param(c,"@seat",seat);
            if(Convert.ToInt32(await c.ExecuteScalarAsync(ct))==1){await tx.RollbackAsync(ct);return(null,"One or more seats were just taken. Please select other seats.");}
        }
        var now=DateTime.UtcNow;var id="BK-"+Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var booking=new Booking(id,req.ShowId,seats,req.Customer.Trim(),price.Value*seats.Count,"held",now,now.AddSeconds(120));
        await using(var c=Command(cn,tx,"INSERT dbo.Bookings(Id,ShowId,Customer,Amount,Status,CreatedAtUtc,ExpiresAtUtc) VALUES(@id,@show,@customer,@amount,'held',@created,@expires)"))
        {Param(c,"@id",id);Param(c,"@show",req.ShowId);Param(c,"@customer",booking.Customer);Param(c,"@amount",booking.Amount);Param(c,"@created",now);Param(c,"@expires",booking.ExpiresAtUtc);await c.ExecuteNonQueryAsync(ct);}
        foreach(var seat in seats){await using var c=Command(cn,tx,"INSERT dbo.BookingSeats(BookingId,ShowId,SeatId) VALUES(@id,@show,@seat)");Param(c,"@id",id);Param(c,"@show",req.ShowId);Param(c,"@seat",seat);await c.ExecuteNonQueryAsync(ct);}
        await tx.CommitAsync(ct);return(booking,null);
    }
    public async Task<(Booking? booking,string? error)> Pay(PaymentRequest req,CancellationToken ct)
    {
        await using var cn=Connect();await cn.OpenAsync(ct);
        string? showId;
        await using(var c=Command(cn,null,"SELECT ShowId FROM dbo.Bookings WHERE Id=@id")){Param(c,"@id",req.BookingId);showId=(string?)await c.ExecuteScalarAsync(ct);}
        if(showId is null)return(null,"Booking not found.");
        await using var tx=(SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await LockShow(cn,tx,showId,ct);
        var old=await LoadBooking(cn,tx,req.BookingId,ct);
        if(old is null){await tx.RollbackAsync(ct);return(null,"Booking not found.");}
        if(old.Status=="confirmed"){await tx.CommitAsync(ct);return(old,null);}
        if(old.Status!="held" || old.ExpiresAtUtc<=DateTime.UtcNow){await tx.RollbackAsync(ct);return(null,"Seat hold expired. Please start again.");}
        var status=req.Approve?"confirmed":"failed";
        await using(var c=Command(cn,tx,"UPDATE dbo.Bookings SET Status=@status WHERE Id=@id")){Param(c,"@status",status);Param(c,"@id",old.Id);await c.ExecuteNonQueryAsync(ct);}
        await using(var c=Command(cn,tx,"INSERT dbo.Payments(BookingId,Status,Amount) VALUES(@id,@status,@amount)")){Param(c,"@id",old.Id);Param(c,"@status",req.Approve?"approved":"declined");Param(c,"@amount",old.Amount);await c.ExecuteNonQueryAsync(ct);}
        if(req.Approve){await using var c=Command(cn,tx,"INSERT dbo.Outbox(BookingId,EventType) VALUES(@id,'booking.confirmed')");Param(c,"@id",old.Id);await c.ExecuteNonQueryAsync(ct);}
        await tx.CommitAsync(ct);return(old with {Status=status},null);
    }
    public async Task<(int confirmed,int held,int available,int revenue)> Metrics(CancellationToken ct)
    {
        await using var cn=Connect();await cn.OpenAsync(ct);
        await using var c=Command(cn,null,@"SELECT
(SELECT COUNT(*) FROM dbo.Bookings WHERE Status='confirmed'),
(SELECT COUNT(*) FROM dbo.Bookings WHERE Status='held' AND ExpiresAtUtc>SYSUTCDATETIME()),
(SELECT COUNT(*) FROM dbo.Seats)-(SELECT COUNT(*) FROM dbo.BookingSeats bs JOIN dbo.Bookings b ON b.Id=bs.BookingId WHERE b.Status='confirmed' OR(b.Status='held' AND b.ExpiresAtUtc>SYSUTCDATETIME())),
(SELECT COALESCE(SUM(Amount),0) FROM dbo.Bookings WHERE Status='confirmed')");
        await using var r=await c.ExecuteReaderAsync(ct);await r.ReadAsync(ct);return(r.GetInt32(0),r.GetInt32(1),r.GetInt32(2),r.GetInt32(3));
    }
    public async Task<List<string>> Expire(CancellationToken ct)
    {
        await using var cn=Connect();await cn.OpenAsync(ct);
        await using var c=Command(cn,null,"UPDATE dbo.Bookings SET Status='expired' OUTPUT inserted.ShowId WHERE Status='held' AND ExpiresAtUtc<=SYSUTCDATETIME()");
        var changed=new List<string>();await using var r=await c.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))changed.Add(r.GetString(0));return changed.Distinct().ToList();
    }
    public async Task<List<string>> ProcessOutbox(CancellationToken ct)
    {
        await using var cn=Connect();await cn.OpenAsync(ct);
        await using var c=Command(cn,null,@";WITH pending AS (SELECT TOP (20) * FROM dbo.Outbox WITH (READPAST,UPDLOCK,ROWLOCK) WHERE ProcessedAtUtc IS NULL ORDER BY Id)
UPDATE pending SET ProcessedAtUtc=SYSUTCDATETIME() OUTPUT inserted.BookingId");
        var ids=new List<string>();await using var r=await c.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))ids.Add(r.GetString(0));return ids;
    }
    public async Task Reset(CancellationToken ct)
    {
        await using var cn=Connect();await cn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await cn.BeginTransactionAsync(ct);
        foreach(var table in new[]{"Outbox","Payments","BookingSeats","Bookings"})
        {await using var c=Command(cn,tx,$"DELETE FROM dbo.{table}");await c.ExecuteNonQueryAsync(ct);}
        await tx.CommitAsync(ct);
    }
}
