using Knowledge_Center_API.Models.Seasons;
using Knowledge_Center_API.Models.Tracking;
using Knowledge_Center_API.Services.Core;
using static Knowledge_Center_API.Services.Core.TrackingSummaryBuilder;

namespace Knowledge_Center_API.Tests
{
    public class TrackingSummaryBuilderTests
    {
        private static readonly DateTime Start = new(2026, 11, 1, 9, 0, 0);
        private static readonly DateOnly Day0 = new(2026, 11, 1);

        private static readonly NodeInfo FocusNode = new(1, "Query planning", 10, "Databases");
        private static readonly NodeInfo PassiveNode = new(2, "XSS", 20, "Web Security");
        private static readonly NodeInfo OutsideNode = new(3, "Gradient descent", 30, "ML");

        private static readonly List<SeasonDomain> Members = new()
        {
            new SeasonDomain { DomainId = 10, DomainName = "Databases", Role = "Focus" },
            new SeasonDomain { DomainId = 20, DomainName = "Web Security", Role = "Passive" }
        };

        /* ===================== TIMER ===================== */

        [Fact]
        public void FocusedSeconds_SubtractsPastAndCurrentPauses()
        {
            // 30 minutes in, 5 minutes paused earlier, paused again for the last 2.
            var now = Start.AddMinutes(30);
            Assert.Equal(23 * 60, FocusedSeconds(Start, 5 * 60, now.AddMinutes(-2), now));
            Assert.Equal(25 * 60, FocusedSeconds(Start, 5 * 60, null, now));
            Assert.Equal(7 * 60, TotalPausedSeconds(5 * 60, now.AddMinutes(-2), now));
        }

        [Fact]
        public void FocusedSeconds_NeverNegative()
        {
            Assert.Equal(0, FocusedSeconds(Start, 0, null, Start.AddSeconds(-5)));
            Assert.Equal(0, FocusedSeconds(Start, 600, null, Start.AddMinutes(1)));
        }

        [Fact]
        public void ApplyLive_ReportsRemainingUntilPlannedTimeIsUp()
        {
            var session = new TrackingSession { Status = "Running", PlannedMinutes = 25, StartedAt = Start };

            ApplyLive(session, Start.AddMinutes(10));
            Assert.Equal(15 * 60, session.RemainingSeconds);
            Assert.False(session.IsPlannedTimeUp);

            ApplyLive(session, Start.AddMinutes(40));
            Assert.Equal(0, session.RemainingSeconds);
            Assert.True(session.IsPlannedTimeUp);
        }

        [Fact]
        public void ApplyLive_LeavesClosedSessionsAlone()
        {
            var session = new TrackingSession { Status = "Completed", PlannedMinutes = 25, StartedAt = Start, FocusedSeconds = 600 };

            ApplyLive(session, Start.AddHours(5));

            Assert.Equal(600, session.FocusedSeconds);
            Assert.Null(session.RemainingSeconds);
            Assert.False(session.IsPlannedTimeUp);
        }

        /* ===================== STREAKS ===================== */

        [Fact]
        public void Streaks_CurrentRunsBackFromToday()
        {
            var days = new[] { Day0, Day0.AddDays(1), Day0.AddDays(3), Day0.AddDays(4), Day0.AddDays(5) };

            var (current, longest) = Streaks(days, Day0.AddDays(5));

            Assert.Equal(3, current);
            Assert.Equal(3, longest);
        }

        [Fact]
        public void Streaks_TodayNotTickedYetDoesNotBreakIt()
        {
            var days = new[] { Day0, Day0.AddDays(1), Day0.AddDays(2) };

            Assert.Equal(3, Streaks(days, Day0.AddDays(3)).Current);
            Assert.Equal(0, Streaks(days, Day0.AddDays(4)).Current);
        }

        [Fact]
        public void Streaks_IgnoreDaysAfterTo()
        {
            var days = new[] { Day0, Day0.AddDays(1), Day0.AddDays(2), Day0.AddDays(3) };

            var (current, longest) = Streaks(days, Day0.AddDays(1));

            Assert.Equal(2, current);
            Assert.Equal(2, longest);
        }

        /* ===================== SUMMARIES ===================== */

        [Fact]
        public void BuildNode_SummarisesTheRange()
        {
            var checkIns = new[] { Day0, Day0.AddDays(1), Day0.AddDays(1), Day0.AddDays(9), Day0.AddDays(-1) };
            var sessions = new[]
            {
                new FocusSpan(FocusNode, Start, 25 * 60),
                new FocusSpan(FocusNode, Start.AddDays(1), 20 * 60 + 30)
            };

            var summary = BuildNode(FocusNode, Day0, Day0.AddDays(9), checkIns, sessions);

            Assert.Equal(10, summary.DaysInRange);
            Assert.Equal(3, summary.CheckInDays);
            Assert.Equal(30.0, summary.Consistency);
            Assert.Equal(new[] { Day0, Day0.AddDays(1), Day0.AddDays(9) }, summary.CheckInDates);
            Assert.Equal(Day0.AddDays(9), summary.LastCheckIn);
            Assert.Equal(1, summary.CurrentStreak);
            Assert.Equal(2, summary.LongestStreak);
            Assert.Equal(2, summary.FocusSessions);
            Assert.Equal(46, summary.FocusMinutes);
            Assert.Equal(Start.AddDays(1), summary.LastFocusAt);
            Assert.Null(summary.Role);
        }

        [Fact]
        public void BuildSeason_GivesEveryTrackedNodeItsRole()
        {
            var checkIns = new List<CheckInDay>
            {
                new(FocusNode, Day0), new(FocusNode, Day0.AddDays(1)),
                new(PassiveNode, Day0),
                new(OutsideNode, Day0.AddDays(2))
            };
            var sessions = new List<FocusSpan>
            {
                new(FocusNode, Start, 30 * 60),
                new(OutsideNode, Start.AddDays(3), 10 * 60)
            };

            var tracking = BuildSeason(Day0, Day0.AddDays(5), checkIns, sessions, Members);

            Assert.Equal(4, tracking.CheckIns);
            Assert.Equal(2, tracking.FocusSessions);
            Assert.Equal(40, tracking.FocusMinutes);
            Assert.Equal(4, tracking.TrackedDays);
            Assert.Equal(75.0, tracking.FocusMinutesShare);
            Assert.Equal(new[] { "Focus", "Passive", "Outside" }, tracking.Nodes.Select(n => n.Role));
            Assert.Equal(2, tracking.Nodes[0].CheckInDays);
            Assert.All(tracking.Nodes, n => Assert.Null(n.Sessions));
        }

        [Fact]
        public void BuildSeason_EmptyIsZeroes()
        {
            var tracking = BuildSeason(Day0, Day0.AddDays(5), new List<CheckInDay>(), new List<FocusSpan>(), Members);

            Assert.Equal(0, tracking.FocusMinutesShare);
            Assert.Empty(tracking.Nodes);
        }

        [Fact]
        public void BuildDay_MergesTickOffsAndFocus()
        {
            var checkIns = new[]
            {
                new TrackingCheckIn { NodeId = 2, NodeTitle = "XSS", DomainId = 20, DomainName = "Web Security", Day = Day0, Note = "Read the OWASP page" }
            };
            var sessions = new[]
            {
                new FocusSpan(FocusNode, Start, 25 * 60),
                new FocusSpan(FocusNode, Start.AddHours(1), 25 * 60),
                new FocusSpan(PassiveNode, Start.AddHours(2), 5 * 60)
            };

            var day = BuildDay(checkIns, sessions);

            Assert.Equal(new[] { 2, 1 }, day.Select(n => n.NodeId));
            Assert.True(day[0].CheckedIn);
            Assert.Equal("Read the OWASP page", day[0].CheckInNote);
            Assert.Equal(5, day[0].FocusMinutes);
            Assert.False(day[1].CheckedIn);
            Assert.Equal(2, day[1].FocusSessions);
            Assert.Equal(50, day[1].FocusMinutes);
        }
    }
}
