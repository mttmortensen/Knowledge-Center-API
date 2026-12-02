namespace Knowledge_Center_API.Models.Seasons
{
    /*
     * Activity from StartedAt to EndedAt (or now, while Active). While a
     * season is active, work counts under the domain its Knowledge Node is in
     * today. An ended season keeps the stats it ended with (stored as
     * StatsSnapshot), unless it ended before snapshots existed.
     */
    public class SeasonStatsDto
    {
        public DateTime From { get; set; }
        public DateTime To { get; set; }

        // Days with any log, action, Learn entry, tick-off or completed focus session.
        public int ActiveDays { get; set; }

        // Share (0-100) of scored activity that landed in Focus domains. Learn
        // entries in sessions without a Knowledge Node aren't scored. Ticks are.
        public double FocusShare { get; set; }

        public SeasonActivityTotalsDto Totals { get; set; } = new();
        public List<SeasonDomainStatsDto> ByDomain { get; set; } = new();
        // Every Knowledge Node with scored work, highest score first. Keeps its
        // old name because ended seasons store this DTO as JSON (StatsSnapshot).
        public List<SeasonNodeStatsDto> TopKnowledgeNodes { get; set; } = new();

        // Learn entries whose session isn't filed under a Knowledge Node.
        public int UnfiledLearnEntries { get; set; }

        // Focus timers and daily tick-offs, with per-node tracker details.
        public SeasonTrackingDto Tracking { get; set; } = new();
    }
}
