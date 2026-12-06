/*
  Audit: lottery tickets whose play date or draw time is not their drawing's (PR #16 / #18)

  Each DrawingDetails row is one dated draw (UTC). Until lottery-ui sent the drawing's own date
  (PR #16) and lottery-service refused any other date (PR #18, PLAY_DATE_MISMATCH), a ticket
  could be stored with a DateToPlay from the request and an EventDate built from that day plus
  the drawing's time of day: a ticket on one drawing that names another day's draw.

  Nothing grades lottery tickets yet, so no payout is affected. Run this before grading is built.
  The price of a ticket does not depend on the date, so no money needs to move.

  What Apply=1 changes (lottery-service database only), for every ticket listed:
    - DateToPlay  := the drawing's UTC date
    - EventDate   := the drawing's DrawingDate
    - Description := each "MMM-dd" prefix of the old play date replaced by the drawing's date
  The ledger memo in accounts-service ("Lottery <drawing> <date>") is not changed; the report
  lists the old date so a person can match ledger entries if needed.

  Usage (sqlcmd). Both variables are required; Apply=0 is a dry run that changes nothing.
    sqlcmd -S <server> -U <user> -P <password> -i 2026-12_lottery-ticket-play-date-audit.sql ^
           -v LotteryDb=COGDB_Lottery Apply=0

  Idempotent: once applied, a second run lists no tickets.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

USE [$(LotteryDb)];

IF '$(Apply)' NOT IN ('0', '1')
    THROW 50040, 'Apply must be 0 (dry run) or 1.', 1;

DECLARE @Mismatched TABLE (
    TicketId        BIGINT        NOT NULL PRIMARY KEY,
    DrawingDetailId BIGINT        NOT NULL,
    DrawingName     NVARCHAR(100) NOT NULL,
    OldDateToPlay   DATE          NOT NULL,
    NewDateToPlay   DATE          NOT NULL,
    OldEventDate    DATETIME2     NOT NULL,
    NewEventDate    DATETIME2     NOT NULL,
    CustomerId      INT           NOT NULL,
    Total           DECIMAL(18,2) NOT NULL,
    PurchasedAt     DATETIME2     NOT NULL);

INSERT INTO @Mismatched
SELECT t.Id, d.Id, d.Name,
       t.DateToPlay, CAST(d.DrawingDate AS DATE),
       t.EventDate, d.DrawingDate,
       t.CustomerId, t.Total, t.PurchasedAt
FROM dbo.LotteryTickets t
JOIN dbo.DrawingDetails d ON d.Id = t.DrawingDetailId
WHERE t.DateToPlay <> CAST(d.DrawingDate AS DATE)
   OR t.EventDate  <> d.DrawingDate;

DECLARE @Count INT = (SELECT COUNT(*) FROM @Mismatched);
PRINT CONCAT('Tickets whose play date or draw time is not their drawing''s: ', @Count);

SELECT TicketId, DrawingDetailId, DrawingName, OldDateToPlay, NewDateToPlay,
       OldEventDate, NewEventDate, CustomerId, Total, PurchasedAt
FROM @Mismatched
ORDER BY PurchasedAt;

IF '$(Apply)' = '1' AND @Count > 0
BEGIN
    BEGIN TRANSACTION;

    UPDATE t
    SET t.DateToPlay  = m.NewDateToPlay,
        t.EventDate   = m.NewEventDate,
        t.Description = REPLACE(t.Description,
                                FORMAT(m.OldDateToPlay, 'MMM-dd', 'en-US') + ' ',
                                FORMAT(m.NewDateToPlay, 'MMM-dd', 'en-US') + ' ')
    FROM dbo.LotteryTickets t
    JOIN @Mismatched m ON m.TicketId = t.Id;

    PRINT CONCAT('Corrected tickets: ', @@ROWCOUNT);
    COMMIT TRANSACTION;
END
ELSE IF '$(Apply)' = '0'
    PRINT 'Dry run (Apply=0): nothing changed.';
