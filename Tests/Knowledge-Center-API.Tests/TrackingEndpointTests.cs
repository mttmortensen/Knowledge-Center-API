using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Knowledge_Center_API.Models.KnowledgeNodes;
using Knowledge_Center_API.Models.Seasons;
using Knowledge_Center_API.Models.Tracking;
using Knowledge_Center_API.Services.Core;
using Knowledge_Center_API.Services.Security;

namespace Knowledge_Center_API.Tests
{
    /*
     * Tracking. Only one timer can be open in the whole database, and only one
     * season active, so every test starts by clearing tracking and seasons, and
     * seeds its own domains and nodes.
     */
    public class TrackingDbFixture : IDisposable
    {
        public TestApiFactory Factory { get; } = new();

        public TrackingDbFixture()
        {
            if (string.IsNullOrWhiteSpace(TestDatabase.ConnectionString)) return;
            TestDatabase.Reset();
        }

        public HttpClient CreateClient()
        {
            return Factory.CreateSignedInClient();
        }

        public void Dispose() => Factory.Dispose();
    }

    [Collection(DatabaseCollection.Name)]
    public class TrackingEndpointTests : IClassFixture<TrackingDbFixture>
    {
        private readonly HttpClient _client;

        public TrackingEndpointTests(TrackingDbFixture fx)
        {
            _client = fx.CreateClient();
            if (!string.IsNullOrWhiteSpace(TestDatabase.ConnectionString))
                TestDatabase.Scalar(@"
                    WITH ""S"" AS (DELETE FROM ""TrackingSessions"" RETURNING 1),
                         ""C"" AS (DELETE FROM ""TrackingCheckIns"" RETURNING 1),
                         ""Z"" AS (DELETE FROM ""Seasons"" RETURNING 1)
                    SELECT (SELECT COUNT(*) FROM ""S"") + (SELECT COUNT(*) FROM ""C"") + (SELECT COUNT(*) FROM ""Z"");");
        }

        /* ===================== HELPERS ===================== */

        private static DateOnly Today => AppClock.Today;

        private static int SeedDomain() =>
            TestDatabase.Scalar($@"INSERT INTO ""Domains"" (""DomainName"", ""DomainStatus"") VALUES ('Domain {Guid.NewGuid():N}', 'Active') RETURNING ""DomainId"";");

        private static int SeedNode(int domainId, bool archived = false) =>
            TestDatabase.Scalar($@"INSERT INTO ""KnowledgeNodes"" (""Title"", ""Description"", ""ConfidenceLevel"", ""Status"", ""CreatedAt"", ""LastUpdated"", ""DomainId"", ""IsArchived"") VALUES ('Node {Guid.NewGuid():N}', 'Desc', 3, 'Learning', now(), now(), {domainId}, {archived}) RETURNING ""Id"";");

        private static int SeedNode() => SeedNode(SeedDomain());

        private async Task<TrackingSession> Start(int nodeId, int? minutes = null)
        {
            var res = await _client.PostAsJsonAsync("/kc/api/tracking/timer/start", new { NodeId = nodeId, PlannedMinutes = minutes });
            Assert.Equal(HttpStatusCode.Created, res.StatusCode);
            return (await res.Content.ReadFromJsonAsync<TrackingSession>())!;
        }

        private async Task<TrackingSession> Post(string action, object? body = null)
        {
            var res = await _client.PostAsJsonAsync($"/kc/api/tracking/timer/{action}", body ?? new { });
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            return (await res.Content.ReadFromJsonAsync<TrackingSession>())!;
        }

        // Moves a session's clock back, as if it had been started (and paused) earlier.
        private static void Backdate(int sessionId, int minutes) =>
            TestDatabase.Scalar($@"
                WITH ""U"" AS (
                    UPDATE ""TrackingSessions""
                    SET ""StartedAt"" = ""StartedAt"" - interval '{minutes} minutes',
                        ""PausedAt"" = ""PausedAt"" - interval '{minutes} minutes'
                    WHERE ""SessionId"" = {sessionId} RETURNING 1)
                SELECT COUNT(*) FROM ""U"";");

        private Task<HttpResponseMessage> Tick(int nodeId, DateOnly? day = null, string? note = null) =>
            _client.PostAsJsonAsync($"/kc/api/tracking/check-ins/{nodeId}", new { Day = day, Note = note });

        /* ===================== TIMER ===================== */

        [DbFact]
        public async Task Timer_StartsWithDefaultsAndShowsAsOpen()
        {
            int node = SeedNode();

            var started = await Start(node);
            var timer = await _client.GetFromJsonAsync<TrackingSession>("/kc/api/tracking/timer");

            Assert.Equal("Running", started.Status);
            Assert.Equal(25, started.PlannedMinutes);
            Assert.Equal(node, timer!.NodeId);
            Assert.False(string.IsNullOrEmpty(timer.NodeTitle));
            Assert.InRange(timer.RemainingSeconds!.Value, 25 * 60 - 5, 25 * 60);
        }

        [DbFact]
        public async Task Timer_OnlyOneCanBeOpen()
        {
            int a = SeedNode(), b = SeedNode();
            await Start(a);

            var second = await _client.PostAsJsonAsync("/kc/api/tracking/timer/start", new { NodeId = b });

            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        }

        [DbFact]
        public async Task Timer_RejectsBadInput()
        {
            int archived = SeedNode(SeedDomain(), archived: true);

            var missing = await _client.PostAsJsonAsync("/kc/api/tracking/timer/start", new { NodeId = 999999 });
            var tooLong = await _client.PostAsJsonAsync("/kc/api/tracking/timer/start", new { NodeId = SeedNode(), PlannedMinutes = 500 });
            var archivedRes = await _client.PostAsJsonAsync("/kc/api/tracking/timer/start", new { NodeId = archived });

            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, archivedRes.StatusCode);
        }

        [DbFact]
        public async Task Timer_NoOpenTimerIsNoContentAndConflicts()
        {
            Assert.Equal(HttpStatusCode.NoContent, (await _client.GetAsync("/kc/api/tracking/timer")).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsJsonAsync("/kc/api/tracking/timer/stop", new { })).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsync("/kc/api/tracking/timer/pause", null)).StatusCode);
        }

        [DbFact]
        public async Task Timer_PausedTimeIsNotFocusedTime()
        {
            var session = await Start(SeedNode());
            Backdate(session.SessionId, 20);

            var paused = await Post("pause");
            Backdate(session.SessionId, 10);   // started 30 min ago, paused for the last 10
            var pausedAgain = await _client.PostAsync("/kc/api/tracking/timer/pause", null);
            var resumed = await Post("resume");
            var stopped = await Post("stop", new { Note = "Read chapter 3" });

            Assert.Equal("Paused", paused.Status);
            Assert.Equal(HttpStatusCode.Conflict, pausedAgain.StatusCode);
            Assert.Equal("Running", resumed.Status);
            Assert.InRange(resumed.PausedSeconds, 10 * 60, 10 * 60 + 5);
            Assert.Equal("Completed", stopped.Status);
            Assert.InRange(stopped.FocusedSeconds, 20 * 60, 20 * 60 + 5);
            Assert.False(stopped.IsPlannedTimeUp);
            Assert.Null(stopped.RemainingSeconds);
            Assert.Equal("Read chapter 3", stopped.Note);
        }

        [DbFact]
        public async Task Timer_StoppingWhilePausedCountsUpToThePause()
        {
            var session = await Start(SeedNode(), minutes: 25);
            Backdate(session.SessionId, 30);
            await Post("pause");
            Backdate(session.SessionId, 15);

            var stopped = await Post("stop");

            Assert.InRange(stopped.FocusedSeconds, 30 * 60, 30 * 60 + 5);
            Assert.True(stopped.IsPlannedTimeUp);
        }

        [DbFact]
        public async Task Timer_StopCanTickTheNodeOff()
        {
            int node = SeedNode();
            await Start(node);

            await Post("stop", new { CheckIn = true });
            var checkIns = await _client.GetFromJsonAsync<List<TrackingCheckIn>>($"/kc/api/tracking/check-ins?nodeId={node}");

            Assert.Single(checkIns!);
            Assert.Equal(Today, checkIns![0].Day);
        }

        [DbFact]
        public async Task Timer_CancelledSessionsDoNotCount()
        {
            int node = SeedNode();
            var session = await Start(node);
            Backdate(session.SessionId, 10);

            var cancelled = await Post("cancel");
            var day = await _client.GetFromJsonAsync<TrackingDayDto>("/kc/api/tracking/day");
            var all = await _client.GetFromJsonAsync<List<TrackingSession>>($"/kc/api/tracking/sessions?nodeId={node}");

            Assert.Equal("Cancelled", cancelled.Status);
            Assert.Equal(0, day!.FocusSessions);
            Assert.Null(day.OpenTimer);
            Assert.Single(all!);
        }

        /* ===================== SESSIONS ===================== */

        [DbFact]
        public async Task Sessions_OpenOnesCanNotBeDeleted()
        {
            var session = await Start(SeedNode());

            var whileOpen = await _client.DeleteAsync($"/kc/api/tracking/sessions/{session.SessionId}");
            await Post("stop");
            var afterStop = await _client.DeleteAsync($"/kc/api/tracking/sessions/{session.SessionId}");
            var again = await _client.DeleteAsync($"/kc/api/tracking/sessions/{session.SessionId}");

            Assert.Equal(HttpStatusCode.Conflict, whileOpen.StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, afterStop.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        }

        [DbFact]
        public async Task Sessions_DeletingATimerTakesItsTickWithIt()
        {
            int node = SeedNode();
            var saved = await Start(node);
            await Post("stop", new { CheckIn = true });
            await Start(node);
            await Post("stop", new { CheckIn = true });
            (await Tick(node)).EnsureSuccessStatusCode();

            var before = await _client.GetFromJsonAsync<List<TrackingCheckIn>>($"/kc/api/tracking/check-ins?nodeId={node}");
            var delete = await _client.DeleteAsync($"/kc/api/tracking/sessions/{saved.SessionId}");
            var after = await _client.GetFromJsonAsync<List<TrackingCheckIn>>($"/kc/api/tracking/check-ins?nodeId={node}");

            Assert.Equal(3, before!.Count);
            Assert.Single(before, c => c.SessionId == saved.SessionId);
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
            Assert.Equal(2, after!.Count);
            Assert.DoesNotContain(after, c => c.SessionId == saved.SessionId);
            Assert.Single(after, c => c.SessionId == null);
        }

        [DbFact]
        public async Task Sessions_FiltersByStatusAndRejectsUnknownOnes()
        {
            int node = SeedNode();
            await Start(node);
            await Post("stop");
            await Start(node);
            await Post("cancel");

            var completed = await _client.GetFromJsonAsync<List<TrackingSession>>($"/kc/api/tracking/sessions?nodeId={node}&status=Completed");
            var bad = await _client.GetAsync("/kc/api/tracking/sessions?status=Nope");

            Assert.Single(completed!);
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }

        /* ===================== CHECK-INS ===================== */

        [DbFact]
        public async Task CheckIn_AddsATickEveryTime()
        {
            int node = SeedNode();

            var first = await Tick(node, note: "Finished the index chapter");
            var again = await Tick(node);
            var checkIns = await _client.GetFromJsonAsync<List<TrackingCheckIn>>($"/kc/api/tracking/check-ins?nodeId={node}");
            var details = await _client.GetFromJsonAsync<KnowledgeNodeDetailsWithLogsDto>($"/kc/api/knowledge-nodes/{node}");

            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            Assert.Equal(2, checkIns!.Count);
            Assert.All(checkIns, c => Assert.Equal(Today, c.Day));
            Assert.Equal("Finished the index chapter", checkIns.Single(c => c.Note != null).Note);
            Assert.Equal(2, details!.Ticks.Ticks);
            Assert.Equal(1, details.Ticks.TickDays);
            Assert.Equal(2, details.Ticks.TicksToday);

            // Untick takes back one, the latest.
            var undo = await _client.DeleteAsync($"/kc/api/tracking/check-ins/{node}");
            var left = await _client.GetFromJsonAsync<List<TrackingCheckIn>>($"/kc/api/tracking/check-ins?nodeId={node}");
            Assert.Equal(HttpStatusCode.NoContent, undo.StatusCode);
            Assert.Equal("Finished the index chapter", Assert.Single(left!).Note);
        }

        [DbFact]
        public async Task Stop_TicksEveryTimerThatDay()
        {
            int node = SeedNode();

            for (int i = 0; i < 2; i++)
            {
                await Start(node, 5);
                await Post("stop", new { CheckIn = true });
            }
            var checkIns = await _client.GetFromJsonAsync<List<TrackingCheckIn>>($"/kc/api/tracking/check-ins?nodeId={node}");

            Assert.Equal(2, checkIns!.Count);
        }

        [DbFact]
        public async Task CheckIn_CanBackdateButNotFutureDate()
        {
            int node = SeedNode();

            var yesterday = await Tick(node, Today.AddDays(-1));
            var tomorrow = await Tick(node, Today.AddDays(1));
            var missing = await Tick(999999);
            var archived = await Tick(SeedNode(SeedDomain(), archived: true));

            Assert.Equal(HttpStatusCode.OK, yesterday.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, tomorrow.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, archived.StatusCode);
        }

        [DbFact]
        public async Task CheckIn_Untick()
        {
            int node = SeedNode();
            await Tick(node);
            await Tick(node, Today.AddDays(-2));

            var today = await _client.DeleteAsync($"/kc/api/tracking/check-ins/{node}");
            var older = await _client.DeleteAsync($"/kc/api/tracking/check-ins/{node}?day={Today.AddDays(-2):yyyy-MM-dd}");
            var none = await _client.DeleteAsync($"/kc/api/tracking/check-ins/{node}");

            Assert.Equal(HttpStatusCode.NoContent, today.StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, older.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        }

        [DbFact]
        public async Task CheckIns_GoAwayWithTheirNode()
        {
            int node = SeedNode();
            await Tick(node);
            await Start(node);
            await Post("stop");

            TestDatabase.Scalar($@"WITH ""D"" AS (DELETE FROM ""KnowledgeNodes"" WHERE ""Id"" = {node} RETURNING 1) SELECT COUNT(*) FROM ""D"";");

            Assert.Equal(0, TestDatabase.Scalar($@"SELECT COUNT(*) FROM ""TrackingCheckIns"" WHERE ""NodeId"" = {node};"));
            Assert.Equal(0, TestDatabase.Scalar($@"SELECT COUNT(*) FROM ""TrackingSessions"" WHERE ""NodeId"" = {node};"));
        }

        /* ===================== SUMMARIES ===================== */

        [DbFact]
        public async Task Day_ListsTickedAndFocusedNodes()
        {
            int ticked = SeedNode(), focused = SeedNode();
            await Tick(ticked);
            var session = await Start(focused);
            Backdate(session.SessionId, 25);
            await Post("stop");
            await Start(ticked);

            var day = await _client.GetFromJsonAsync<TrackingDayDto>("/kc/api/tracking/day");

            Assert.Equal(Today, day!.Day);
            Assert.NotNull(day.OpenTimer);
            Assert.Equal(1, day.CheckIns);
            Assert.Equal(1, day.FocusSessions);
            Assert.Equal(25, day.FocusMinutes);
            Assert.Equal(new[] { ticked, focused }, day.Nodes.Select(n => n.NodeId));
        }

        [DbFact]
        public async Task NodeSummary_HasStreaksAndSessions()
        {
            int node = SeedNode();
            foreach (int back in new[] { 0, 1, 2, 5 })
                await Tick(node, Today.AddDays(-back));
            var session = await Start(node);
            Backdate(session.SessionId, 25);
            await Post("stop");

            var summary = await _client.GetFromJsonAsync<TrackingNodeSummaryDto>($"/kc/api/tracking/knowledge-node/{node}");
            var missing = await _client.GetAsync("/kc/api/tracking/knowledge-node/999999");

            Assert.Equal(30, summary!.DaysInRange);
            Assert.Equal(Today, summary.To);
            Assert.Equal(4, summary.CheckInDays);
            Assert.Equal(3, summary.CurrentStreak);
            Assert.Equal(3, summary.LongestStreak);
            Assert.Equal(1, summary.FocusSessions);
            Assert.Equal(25, summary.FocusMinutes);
            Assert.Single(summary.Sessions!);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        [DbFact]
        public async Task KnowledgeNode_DetailsCarryTicks()
        {
            int node = SeedNode();
            var empty = await _client.GetFromJsonAsync<KnowledgeNodeDetailsWithLogsDto>($"/kc/api/knowledge-nodes/{node}");

            await Tick(node, Today.AddDays(-1));
            await Tick(node);
            var session = await Start(node);
            Backdate(session.SessionId, 25);
            await Post("stop");
            await Start(node);

            var details = await _client.GetFromJsonAsync<KnowledgeNodeDetailsWithLogsDto>($"/kc/api/knowledge-nodes/{node}");

            Assert.Equal(0, empty!.Ticks.Ticks);
            Assert.False(empty.Ticks.TickedToday);
            Assert.Null(empty.Ticks.LastTick);
            Assert.Equal(2, details!.Ticks.Ticks);
            Assert.True(details.Ticks.TickedToday);
            Assert.Equal(Today, details.Ticks.LastTick);
            Assert.Equal(2, details.Ticks.CurrentStreak);
            Assert.Equal(1, details.Ticks.FocusSessions);
            Assert.Equal(25, details.Ticks.FocusMinutes);
            Assert.True(details.Ticks.TimerOpen);
        }

        /* ===================== SEASONS ===================== */

        private async Task<SeasonDetailsDto> ActiveSeason(int focusDomain)
        {
            var created = await _client.PostAsJsonAsync("/kc/api/seasons", new { Name = "Tracking season", PlannedStart = Today, PlannedEnd = Today.AddDays(30) });
            var season = (await created.Content.ReadFromJsonAsync<SeasonDetailsDto>())!;
            await _client.PutAsJsonAsync($"/kc/api/seasons/{season.SeasonId}/domains", new { Domains = new[] { new { DomainId = focusDomain, Role = "Focus" } } });
            // Start it a few days back so earlier tick-offs fall inside it.
            TestDatabase.Scalar($@"WITH ""U"" AS (UPDATE ""Seasons"" SET ""Status"" = 'Active', ""StartedAt"" = now() - interval '3 days' WHERE ""SeasonId"" = {season.SeasonId} RETURNING 1) SELECT COUNT(*) FROM ""U"";");
            return season;
        }

        [DbFact]
        public async Task Season_ShowsEachTrackedNode()
        {
            int focusDomain = SeedDomain();
            int focusNode = SeedNode(focusDomain), outsideNode = SeedNode();
            var season = await ActiveSeason(focusDomain);

            await Tick(focusNode, Today.AddDays(-1));
            await Tick(focusNode);
            await Tick(outsideNode, Today.AddDays(-10)); // before the season
            var session = await Start(outsideNode);
            Backdate(session.SessionId, 30);
            await Post("stop");

            var details = await _client.GetFromJsonAsync<SeasonDetailsDto>($"/kc/api/seasons/{season.SeasonId}");
            var tracking = details!.Stats!.Tracking;

            Assert.Equal(2, tracking.CheckIns);
            Assert.Equal(1, tracking.FocusSessions);
            Assert.Equal(30, tracking.FocusMinutes);
            Assert.Equal(0, tracking.FocusMinutesShare);
            Assert.Equal(new[] { focusNode, outsideNode }, tracking.Nodes.Select(n => n.NodeId));
            Assert.Equal("Focus", tracking.Nodes[0].Role);
            Assert.Equal(2, tracking.Nodes[0].CurrentStreak);
            Assert.Equal("Outside", tracking.Nodes[1].Role);
            Assert.Equal(0, tracking.Nodes[1].CheckInDays);
            Assert.True(details.Stats.ActiveDays >= 2);
        }

        [DbFact]
        public async Task Season_NodeTrackingEndpoint()
        {
            int focusDomain = SeedDomain();
            int node = SeedNode(focusDomain);
            var season = await ActiveSeason(focusDomain);
            await Tick(node);
            await Start(node);
            await Post("stop");

            var summary = await _client.GetFromJsonAsync<TrackingNodeSummaryDto>($"/kc/api/seasons/{season.SeasonId}/tracking/{node}");
            var missingNode = await _client.GetAsync($"/kc/api/seasons/{season.SeasonId}/tracking/999999");
            var missingSeason = await _client.GetAsync($"/kc/api/seasons/999999/tracking/{node}");

            var planned = await _client.PostAsJsonAsync("/kc/api/seasons", new { Name = "Later", PlannedStart = Today.AddDays(60), PlannedEnd = Today.AddDays(90) });
            var plannedId = (await planned.Content.ReadFromJsonAsync<SeasonDetailsDto>())!.SeasonId;
            var notStarted = await _client.GetAsync($"/kc/api/seasons/{plannedId}/tracking/{node}");

            Assert.Equal("Focus", summary!.Role);
            Assert.Equal(1, summary.CheckInDays);
            Assert.Single(summary.Sessions!);
            Assert.Equal(HttpStatusCode.NotFound, missingNode.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, missingSeason.StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, notStarted.StatusCode);
        }
    }

    /*
     * Demo mode never touches the database, so these run with or without KC_TEST_DB.
     */
    public class TrackingDemoModeTests : IClassFixture<TestApiFactory>
    {
        private readonly HttpClient _client;

        public TrackingDemoModeTests(TestApiFactory factory)
        {
            _client = factory.CreateDemoClient();
        }

        [Fact]
        public async Task Demo_HasARunningTimerAndHistory()
        {
            var timer = await _client.GetFromJsonAsync<TrackingSession>("/kc/api/tracking/timer");
            var yesterday = await _client.GetFromJsonAsync<TrackingDayDto>($"/kc/api/tracking/day?date={AppClock.Today.AddDays(-1):yyyy-MM-dd}");
            var node = await _client.GetFromJsonAsync<TrackingNodeSummaryDto>($"/kc/api/tracking/knowledge-node/{timer!.NodeId}");

            Assert.Equal("Running", timer.Status);
            Assert.InRange(timer.FocusedSeconds, 10 * 60 - 5, 10 * 60 + 5);
            Assert.NotEmpty(yesterday!.Nodes);
            Assert.True(node!.CheckInDays > 0);
            Assert.NotEmpty(node.Sessions!);

            var details = await _client.GetFromJsonAsync<KnowledgeNodeDetailsWithLogsDto>($"/kc/api/knowledge-nodes/{timer.NodeId}");
            Assert.True(details!.Ticks.Ticks > 0);
            Assert.True(details.Ticks.TimerOpen);
        }

        [Fact]
        public async Task Demo_ActiveSeasonShowsTracking()
        {
            var current = await _client.GetFromJsonAsync<SeasonDetailsDto>("/kc/api/seasons/current");
            var tracking = current!.Stats!.Tracking;
            var nodeRes = await _client.GetFromJsonAsync<TrackingNodeSummaryDto>($"/kc/api/seasons/{current.SeasonId}/tracking/{tracking.Nodes[0].NodeId}");

            Assert.NotEmpty(tracking.Nodes);
            Assert.Equal("Focus", tracking.Nodes[0].Role);
            Assert.Contains(tracking.Nodes, n => n.Role == "Passive");
            Assert.True(tracking.FocusMinutes > 0);
            Assert.True(tracking.FocusMinutesShare > 50);
            Assert.Equal("Focus", nodeRes!.Role);
        }

        [Fact]
        public async Task Demo_WritesAreBlocked()
        {
            var start = await _client.PostAsJsonAsync("/kc/api/tracking/timer/start", new { NodeId = 1 });
            var stop = await _client.PostAsJsonAsync("/kc/api/tracking/timer/stop", new { });
            var tick = await _client.PutAsJsonAsync("/kc/api/tracking/check-ins/1", new { });

            Assert.Equal(HttpStatusCode.Forbidden, start.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, stop.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, tick.StatusCode);
        }
    }
}
