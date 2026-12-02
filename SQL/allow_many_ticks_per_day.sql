-- =====================================================================
-- Tracking: a node can be ticked off more than once a day.
--
-- Each Tick is its own row (CheckInId) instead of one row per node and day,
-- so every timer saved and every manual Tick counts. Streaks and
-- consistency still go by distinct days.
--
-- Before this, a second Tick on a ticked day was folded into the first. On
-- days a node was ticked, this restores one Tick per completed timer that
-- day (a timer ticks its node when it's saved, so those were the lost ones).
-- That runs once, with the key change; re-running the file is a no-op.
--
-- Run on mrtn-psql itself, like the other migrations:
--   scp SQL/allow_many_ticks_per_day.sql matt@10.0.0.225:~/
--   ssh matt@10.0.0.225 'psql -h localhost -U kc_user -d kc_db -f ~/allow_many_ticks_per_day.sql'
-- =====================================================================

ALTER TABLE "TrackingCheckIns" ADD COLUMN IF NOT EXISTS "CheckInId" SERIAL;

DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'PK_TrackingCheckIns'
          AND conrelid = '"TrackingCheckIns"'::regclass
          AND array_length(conkey, 1) = 2
    ) THEN
        ALTER TABLE "TrackingCheckIns" DROP CONSTRAINT "PK_TrackingCheckIns";
        ALTER TABLE "TrackingCheckIns" ADD CONSTRAINT "PK_TrackingCheckIns" PRIMARY KEY ("CheckInId");

        INSERT INTO "TrackingCheckIns" ("NodeId", "Day", "Note", "CreatedAt")
        SELECT t."NodeId", t."Day", NULL, t."Day"::timestamp + interval '12 hours'
        FROM (
            SELECT c."NodeId", c."Day",
                   (SELECT COUNT(*) FROM "TrackingSessions" s
                    WHERE s."NodeId" = c."NodeId" AND s."Status" = 'Completed'
                      AND s."EndedAt"::date = c."Day") - COUNT(*) AS "Missing"
            FROM "TrackingCheckIns" c
            GROUP BY c."NodeId", c."Day"
        ) t
        CROSS JOIN LATERAL generate_series(1, GREATEST(t."Missing", 0)::int)
        WHERE t."Missing" > 0;
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS "IX_TrackingCheckIns_NodeId_Day" ON "TrackingCheckIns" ("NodeId", "Day");
