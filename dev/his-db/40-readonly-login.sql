-- The app's login: read-only, as it will be on the real HIS. It can read both databases and run the HIS procedures and
-- functions, and nothing else. (On the real HIS, the DBA grants EXECUTE on the listed procedures and functions only.)
IF SUSER_ID('or_tracker_ro') IS NULL
    CREATE LOGIN or_tracker_ro WITH PASSWORD = '$(RO_PASSWORD)', CHECK_POLICY = OFF;
GO
USE HISGENX;
GO
IF USER_ID('or_tracker_ro') IS NULL CREATE USER or_tracker_ro FOR LOGIN or_tracker_ro;
ALTER ROLE db_datareader ADD MEMBER or_tracker_ro;
GRANT EXECUTE TO or_tracker_ro;
GO
USE SENTRY;
GO
IF USER_ID('or_tracker_ro') IS NULL CREATE USER or_tracker_ro FOR LOGIN or_tracker_ro;
ALTER ROLE db_datareader ADD MEMBER or_tracker_ro;
GO
