IF DB_ID(N'TheatreFlow') IS NULL CREATE DATABASE TheatreFlow;
GO
USE TheatreFlow;
GO
IF OBJECT_ID('dbo.Movies','U') IS NULL
CREATE TABLE dbo.Movies (Id nvarchar(20) NOT NULL PRIMARY KEY, Title nvarchar(150) NOT NULL, Genre nvarchar(100) NOT NULL, Duration nvarchar(30) NOT NULL, Rating nvarchar(30) NOT NULL, Poster nvarchar(20) NOT NULL, Color nvarchar(20) NOT NULL);
IF OBJECT_ID('dbo.Shows','U') IS NULL
CREATE TABLE dbo.Shows (Id nvarchar(20) NOT NULL PRIMARY KEY, MovieId nvarchar(20) NOT NULL REFERENCES dbo.Movies(Id), Theatre nvarchar(120) NOT NULL, Screen nvarchar(40) NOT NULL, [Time] nvarchar(10) NOT NULL, Price int NOT NULL CHECK (Price >= 0));
IF OBJECT_ID('dbo.Seats','U') IS NULL
CREATE TABLE dbo.Seats (ShowId nvarchar(20) NOT NULL REFERENCES dbo.Shows(Id), SeatId nvarchar(5) NOT NULL, CONSTRAINT PK_Seats PRIMARY KEY(ShowId,SeatId));
IF OBJECT_ID('dbo.Bookings','U') IS NULL
CREATE TABLE dbo.Bookings (Id nvarchar(25) NOT NULL PRIMARY KEY, ShowId nvarchar(20) NOT NULL REFERENCES dbo.Shows(Id), Customer nvarchar(80) NOT NULL, Amount int NOT NULL, Status nvarchar(20) NOT NULL CHECK (Status IN ('held','confirmed','failed','expired')), CreatedAtUtc datetime2(3) NOT NULL, ExpiresAtUtc datetime2(3) NOT NULL);
IF OBJECT_ID('dbo.BookingSeats','U') IS NULL
CREATE TABLE dbo.BookingSeats (BookingId nvarchar(25) NOT NULL REFERENCES dbo.Bookings(Id), ShowId nvarchar(20) NOT NULL, SeatId nvarchar(5) NOT NULL, CONSTRAINT PK_BookingSeats PRIMARY KEY(BookingId, SeatId), CONSTRAINT FK_BookingSeats_Seats FOREIGN KEY(ShowId,SeatId) REFERENCES dbo.Seats(ShowId,SeatId));
IF OBJECT_ID('dbo.Payments','U') IS NULL
CREATE TABLE dbo.Payments (Id uniqueidentifier NOT NULL PRIMARY KEY DEFAULT NEWID(), BookingId nvarchar(25) NOT NULL REFERENCES dbo.Bookings(Id), Status nvarchar(20) NOT NULL, Amount int NOT NULL, CreatedAtUtc datetime2(3) NOT NULL DEFAULT SYSUTCDATETIME());
IF OBJECT_ID('dbo.Outbox','U') IS NULL
CREATE TABLE dbo.Outbox (Id bigint IDENTITY PRIMARY KEY, BookingId nvarchar(25) NOT NULL, EventType nvarchar(40) NOT NULL, CreatedAtUtc datetime2(3) NOT NULL DEFAULT SYSUTCDATETIME(), ProcessedAtUtc datetime2(3) NULL);
GO
IF NOT EXISTS (SELECT 1 FROM dbo.Movies)
INSERT dbo.Movies VALUES
('m1',N'Cosmic Odyssey',N'Sci-Fi • Adventure','2h 28m','UA 13+',N'🌌','purple'),
('m2',N'The Last Fortress',N'Action • Thriller','2h 12m','UA 16+',N'🏰','orange'),
('m3',N'Midnight in Mumbai',N'Mystery • Drama','1h 58m','UA 13+',N'🌃','blue');
IF NOT EXISTS (SELECT 1 FROM dbo.Shows)
INSERT dbo.Shows VALUES ('s1','m1','PVR Phoenix','Audi 1','18:30',280),('s2','m1','INOX R-City','Audi 3','21:15',320),('s3','m2','Cinepolis Andheri','Audi 2','19:00',260),('s4','m3','PVR Phoenix','Audi 4','20:45',240);
INSERT dbo.Seats(ShowId,SeatId)
SELECT sh.Id, CONCAT(CHAR(65+r.n),CONVERT(varchar(2),c.n)) FROM dbo.Shows sh
CROSS JOIN (VALUES (0),(1),(2),(3),(4),(5)) r(n)
CROSS JOIN (VALUES (1),(2),(3),(4),(5),(6),(7),(8),(9),(10)) c(n)
WHERE NOT EXISTS (SELECT 1 FROM dbo.Seats z WHERE z.ShowId=sh.Id AND z.SeatId=CONCAT(CHAR(65+r.n),CONVERT(varchar(2),c.n)));
GO
-- Every operation that changes inventory takes a transaction-scoped application lock for the show.
-- The lock works across app instances sharing this database.
