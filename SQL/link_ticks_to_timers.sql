-- =====================================================================
-- Tracking: a Tick made by saving a timer belongs to that timer.
--
-- Saving a timer with "tick it off" adds a Tick on the node. Deleting the
-- timer afterwards (one left running by mistake, say) used to leave that
-- Tick behind. TrackingCheckIns.SessionId now points at the timer that made
-- the Tick, and deleting the timer deletes its Tick with it (ON DELETE
-- CASCADE). Ticks made by hand keep a NULL SessionId.
--
-- Existing Ticks are linked to their timer where one matches: same node,
-- saved within five seconds of the timer's end (both are written in the
-- same request). Safe to re-run.
--
-- Run on mrtn-psql itself, like the other migrations:
--   scp SQL/link_ticks_to_timers.sql matt@10.0.0.225:~/
--   ssh matt@10.0.0.225 'psql -h localhost -U kc_user -d kc_db -f ~/link_ticks_to_timers.sql'
-- =====================================================================

ALTER TABLE "TrackingCheckIns" ADD COLUMN IF NOT EXISTS "SessionId" INTEGER NULL;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint WHERE conname = 'FK_TrackingCheckIns_TrackingSessions'
    ) THEN
        ALTER TABLE "TrackingCheckIns" ADD CONSTRAINT "FK_TrackingCheckIns_TrackingSessions"
            FOREIGN KEY ("SessionId") REFERENCES "TrackingSessions" ("SessionId") ON DELETE CASCADE;
    END IF;
END $$;

-- One Tick per timer at most.
CREATE UNIQUE INDEX IF NOT EXISTS "UX_TrackingCheckIns_SessionId"
    ON "TrackingCheckIns" ("SessionId") WHERE "SessionId" IS NOT NULL;

-- Backfill: each completed timer takes the closest unlinked Tick on its node
-- saved within five seconds of its end.
UPDATE "TrackingCheckIns" c
SET "SessionId" = m."SessionId"
FROM (
    SELECT DISTINCT ON (s."SessionId") s."SessionId", c2."CheckInId"
    FROM "TrackingSessions" s
    JOIN "TrackingCheckIns" c2
      ON c2."NodeId" = s."NodeId"
     AND c2."SessionId" IS NULL
     AND abs(extract(epoch FROM (c2."CreatedAt" - s."EndedAt"))) <= 5
    WHERE s."Status" = 'Completed'
      AND NOT EXISTS (SELECT 1 FROM "TrackingCheckIns" l WHERE l."SessionId" = s."SessionId")
    ORDER BY s."SessionId", abs(extract(epoch FROM (c2."CreatedAt" - s."EndedAt")))
) m
WHERE c."CheckInId" = m."CheckInId";
