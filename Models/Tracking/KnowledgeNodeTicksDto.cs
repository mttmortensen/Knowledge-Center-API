namespace Knowledge_Center_API.Models.Tracking
{
    /*
     * GET /api/knowledge-nodes/{id} -> Ticks
     *
     * All-time tracking for a node, for its meta data. Called "Ticks" on a node
     * since its Learn count is already shown as sessions.
     */
    public class KnowledgeNodeTicksDto
    {
        // Days the node was ticked off.
        public int Ticks { get; set; }
        public bool TickedToday { get; set; }
        public DateOnly? LastTick { get; set; }
        public int CurrentStreak { get; set; }
        public int LongestStreak { get; set; }

        // Completed focus timers.
        public int FocusSessions { get; set; }
        public int FocusMinutes { get; set; }
        // The open timer (Running or Paused) is on this node.
        public bool TimerOpen { get; set; }
    }
}
