# TheatreFlow.Live — ASP.NET Core .NET 10 + SQL Server

BookMyShow-style interactive demo featuring SQL Server persistence, real-time SignalR seat updates, serializable booking transactions, payment simulation, and an SQL outbox notification worker.

## Requirements

- .NET 10 SDK
- SQL Server 2019+ / SQL Server Express / LocalDB / SQL Server Developer
- Visual Studio (with .NET 10 support), or VS Code

## Setup

1. Open `Database/schema.sql` with SQL Server Management Studio or Azure Data Studio and execute it on your SQL Server instance. It creates `TheatreFlow`, six tables, and seed movies, shows, and seat inventories.
2. Update the connection string in `appsettings.json` to match your SQL Server instance. Example for SQL Express: `Server=.\\SQLEXPRESS;Database=TheatreFlow;Trusted_Connection=True;TrustServerCertificate=True;`. Example for LocalDB: `Server=(localdb)\\MSSQLLocalDB;Database=TheatreFlow;Trusted_Connection=True;TrustServerCertificate=True;`.
3. In the project directory:

   ```bash
   dotnet restore
   dotnet run --environment Development --urls http://localhost:5080
   ```

4. Open http://localhost:5080 in two tabs; hold a seat in one and observe updates in the other.

### Set the connection string without editing files

```bash
dotnet user-secrets init
dotnet user-secrets set "ConnectionStrings:TheatreFlow" "Server=localhost;Database=TheatreFlow;Trusted_Connection=True;TrustServerCertificate=True;"
```

For SQL authentication use `User ID=...;Password=...;` securely via user secrets/environment variables. Do not commit credentials.

## Schema

`Movies` → `Shows` → `Seats` (composite key ShowId + SeatId).
`Bookings` → `BookingSeats` records held/confirmed/failed/expired allocations.
`Payments` tracks simulated payment results.
`Outbox` retains confirmation events for a background worker.

## Concurrency

A seat hold uses a **serializable SQL transaction** and `sp_getapplock` (exclusive, transaction scoped) per show. Conflicting holds are rejected across multiple running web processes connected to the same database. Confirming or declining a booking uses the same lock. Hold expiry is calculated against UTC and is enforced by the inventory and payment queries; a hosted worker marks expired rows and notifies clients through SignalR. Real-time delivery is local to the process: for multiple app instances add a SignalR backplane or Azure SignalR Service.

## API

- `GET /api/catalog` — movies/shows
- `GET /api/shows/{id}/seats` — SQL inventory
- `POST /api/bookings/hold` — `{ "showId":"s1", "seats":["A1","A2"], "customer":"Demo User" }`
- `POST /api/payments/demo` — `{ "bookingId":"BK-...", "approve":true }`
- `GET /api/bookings/{id}` — SQL booking
- `GET /api/metrics` — SQL counts and dashboard
- `POST /api/demo/reset` — development only, deletes all demo bookings/payments
- `SignalR /hubs/live` — realtime seat/flow/dashboard updates

## Design limitations

Payment is simulated; no UPI or other actual transaction occurs. The SQL outbox marks work processed when publishing to the SignalR hub, not after successful delivery to an external service; extend it with retries and delivery tracking for production. The frontend is a single-page static UI on the ASP.NET server; the architecture's CDN, Redis, distributed microservices and theatre workers remain illustrative. There is no authentication or admin authorization; don't deploy the demo reset endpoint in a public environment. For public deployment add authorization, rate limiting, durable broadcast infrastructure and audited payment webhooks.
