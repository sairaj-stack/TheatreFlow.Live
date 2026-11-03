namespace TheatreFlow.Live.Models;

public record Movie(string Id, string Title, string Genre, string Duration, string Rating, string Poster, string Color);
public record Show(string Id, string MovieId, string Theatre, string Screen, string Time, int Price);
public record SeatView(string Id, string Status, string? Owner = null);
public record SeatRequest(string ShowId, List<string> Seats, string Customer);
public record PaymentRequest(string BookingId, bool Approve = true);
public record Booking(string Id, string ShowId, List<string> Seats, string Customer, int Amount, string Status, DateTime CreatedAtUtc, DateTime ExpiresAtUtc);
public record Activity(string Id, DateTime TimeUtc, string Service, string Message, string Type);
