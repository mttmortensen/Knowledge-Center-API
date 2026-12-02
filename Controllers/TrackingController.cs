using Knowledge_Center_API.DataAccess.Demo;
using Knowledge_Center_API.Models.Tracking;
using Knowledge_Center_API.Services.Core;
using Knowledge_Center_API.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace Knowledge_Center_API.Controllers
{
    /// <summary>
    /// Tracking: marking the Knowledge Nodes being worked on, apart from logs.
    /// A focus timer (pomodoro style) runs against one node at a time, and a
    /// node can be ticked off for a day. Seasons show each node's tracking for
    /// the season's window. Requires JWT authentication.
    /// </summary>
    [RequireToken]
    [ApiController]
    [Route("api/tracking")]
    public class TrackingController : ControllerBase
    {
        private readonly TrackingService _trackingService;

        public TrackingController(TrackingService trackingService)
        {
            _trackingService = trackingService;
        }

        private bool IsDemo => User.HasClaim("demo", "true");

        /* ===================== TIMER ===================== */

        /// <summary>
        /// Retrieves the open timer (Running or Paused), with its focused and
        /// remaining seconds as of now.
        /// </summary>
        /// <response code="200">The open timer.</response>
        /// <response code="204">No timer is open.</response>
        [HttpGet("timer")]
        public IActionResult GetTimer()
        {
            var timer = IsDemo ? DemoTracking.OpenTimer() : _trackingService.GetOpenTimer();
            return timer == null ? NoContent() : Ok(timer);
        }

        /// <summary>
        /// Starts a focus timer on a Knowledge Node. Only one timer can be open at
        /// a time. The server doesn't stop it when the planned time is up; it
        /// reports IsPlannedTimeUp and the client stops it.
        /// </summary>
        /// <param name="dto">The node, planned minutes (1-240, default 25) and an optional note.</param>
        /// <response code="201">Timer started.</response>
        /// <response code="400">Invalid input or an archived node.</response>
        /// <response code="404">Knowledge Node not found.</response>
        /// <response code="409">A timer is already open.</response>
        [HttpPost("timer/start")]
        public IActionResult StartTimer([FromBody] TrackingTimerStartDto dto)
        {
            if (IsDemo)
                return StatusCode(403, new { message = "Create operations are disabled in demo mode." });

            return Run(() =>
            {
                var session = _trackingService.StartTimer(dto);
                if (session == null)
                    return NotFound(new { message = $"Knowledge Node with ID {dto.NodeId} not found." });

                return CreatedAtAction(nameof(GetTimer), null, session);
            });
        }

        /// <summary>
        /// Pauses the running timer.
        /// </summary>
        /// <response code="200">Timer paused.</response>
        /// <response code="409">No timer is running, or it's already paused.</response>
        [HttpPost("timer/pause")]
        public IActionResult PauseTimer() => RunUpdate(() => Ok(_trackingService.PauseTimer()));

        /// <summary>
        /// Resumes the paused timer. Paused time doesn't count as focused time.
        /// </summary>
        /// <response code="200">Timer resumed.</response>
        /// <response code="409">No timer is open, or it isn't paused.</response>
        [HttpPost("timer/resume")]
        public IActionResult ResumeTimer() => RunUpdate(() => Ok(_trackingService.ResumeTimer()));

        /// <summary>
        /// Stops the open timer and records it as a completed focus session, which
        /// counts toward stats whether or not the planned time was reached. Set
        /// CheckIn to also tick the node off for today.
        /// </summary>
        /// <param name="dto">Optional note (replaces the session's) and CheckIn flag.</param>
        /// <response code="200">Session completed.</response>
        /// <response code="400">Invalid input.</response>
        /// <response code="409">No timer is open.</response>
        [HttpPost("timer/stop")]
        public IActionResult StopTimer([FromBody] TrackingTimerStopDto? dto) =>
            RunUpdate(() => Ok(_trackingService.StopTimer(dto)));

        /// <summary>
        /// Cancels the open timer. The session is kept as Cancelled but doesn't
        /// count toward stats.
        /// </summary>
        /// <response code="200">Session cancelled.</response>
        /// <response code="409">No timer is open.</response>
        [HttpPost("timer/cancel")]
        public IActionResult CancelTimer() => RunUpdate(() => Ok(_trackingService.CancelTimer()));

        /* ===================== SESSIONS ===================== */

        /// <summary>
        /// Lists focus sessions, newest first.
        /// </summary>
        /// <param name="nodeId">Only this Knowledge Node's sessions.</param>
        /// <param name="from">Started at or after this time.</param>
        /// <param name="to">Started at or before this time.</param>
        /// <param name="status">Running, Paused, Completed or Cancelled.</param>
        /// <param name="limit">1-500, default 100.</param>
        /// <response code="200">The sessions.</response>
        /// <response code="400">Invalid filter.</response>
        [HttpGet("sessions")]
        public IActionResult GetSessions([FromQuery] int? nodeId, [FromQuery] DateTime? from, [FromQuery] DateTime? to,
            [FromQuery] string? status, [FromQuery] int? limit)
        {
            if (IsDemo)
                return Ok(DemoTracking.Sessions(nodeId, from, to, status, limit ?? TrackingService.DefaultSessionLimit));

            return Run(() => Ok(_trackingService.GetSessions(nodeId, from, to, status, limit)));
        }

        /// <summary>
        /// Deletes a completed or cancelled focus session, e.g. one started by
        /// mistake. An open timer is cancelled instead.
        /// </summary>
        /// <param name="id">The session ID.</param>
        /// <response code="204">Session deleted.</response>
        /// <response code="404">Session not found.</response>
        /// <response code="409">The session is still open.</response>
        [HttpDelete("sessions/{id}")]
        public IActionResult DeleteSession(int id)
        {
            if (IsDemo)
                return StatusCode(403, new { message = "Deleting operations are disabled in demo mode." });

            return Run(() => _trackingService.DeleteSession(id)
                ? NoContent()
                : NotFound(new { message = $"Session with ID {id} was not found." }));
        }

        /* ===================== CHECK-INS ===================== */

        /// <summary>
        /// Lists tick-offs, newest day first.
        /// </summary>
        /// <param name="nodeId">Only this Knowledge Node's tick-offs.</param>
        /// <param name="from">First day (yyyy-MM-dd).</param>
        /// <param name="to">Last day (yyyy-MM-dd).</param>
        /// <response code="200">The tick-offs.</response>
        /// <response code="400">Invalid filter.</response>
        [HttpGet("check-ins")]
        public IActionResult GetCheckIns([FromQuery] int? nodeId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to)
        {
            if (IsDemo)
                return Ok(DemoTracking.CheckIns(nodeId, from, to));

            return Run(() => Ok(_trackingService.GetCheckIns(nodeId, from, to)));
        }

        /// <summary>
        /// Adds a Tick on a Knowledge Node for a day: today, or an earlier Day. Every
        /// call adds one, so a node can be ticked many times a day (PUT does the same,
        /// for older clients).
        /// </summary>
        /// <param name="nodeId">The Knowledge Node ID.</param>
        /// <param name="dto">Optional Day (yyyy-MM-dd, not in the future) and note.</param>
        /// <response code="200">The tick-off.</response>
        /// <response code="400">Invalid input, a future day, or an archived node.</response>
        /// <response code="404">Knowledge Node not found.</response>
        [HttpPost("check-ins/{nodeId}")]
        [HttpPut("check-ins/{nodeId}")]
        public IActionResult CheckIn(int nodeId, [FromBody] TrackingCheckInDto? dto)
        {
            if (IsDemo)
                return StatusCode(403, new { message = "Update operations are disabled in demo mode." });

            return Run(() =>
            {
                var checkIn = _trackingService.CheckIn(nodeId, dto);
                return checkIn == null
                    ? NotFound(new { message = $"Knowledge Node with ID {nodeId} not found." })
                    : Ok(checkIn);
            });
        }

        /// <summary>
        /// Takes back a Knowledge Node's latest Tick on a day (today by default).
        /// </summary>
        /// <param name="nodeId">The Knowledge Node ID.</param>
        /// <param name="day">The day (yyyy-MM-dd). Defaults to today.</param>
        /// <response code="204">One Tick removed.</response>
        /// <response code="404">That day wasn't ticked off.</response>
        [HttpDelete("check-ins/{nodeId}")]
        public IActionResult RemoveCheckIn(int nodeId, [FromQuery] DateOnly? day)
        {
            if (IsDemo)
                return StatusCode(403, new { message = "Deleting operations are disabled in demo mode." });

            return Run(() => _trackingService.RemoveCheckIn(nodeId, day)
                ? NoContent()
                : NotFound(new { message = "That Knowledge Node wasn't ticked off on that day." }));
        }

        /* ===================== SUMMARIES ===================== */

        /// <summary>
        /// One day of tracking (today by default): the open timer, and every node
        /// ticked off or focused on that day with its focus minutes.
        /// </summary>
        /// <param name="date">The day (yyyy-MM-dd).</param>
        /// <response code="200">The day.</response>
        [HttpGet("day")]
        public IActionResult GetDay([FromQuery] DateOnly? date)
        {
            if (IsDemo)
                return Ok(DemoTracking.Day(date ?? AppClock.Today));

            return Run(() => Ok(_trackingService.GetDay(date)));
        }

        /// <summary>
        /// A Knowledge Node's tracking over a range of days (default: the last 30
        /// ending today): tick-off days, streaks, consistency, focus minutes and
        /// its focus sessions.
        /// </summary>
        /// <param name="nodeId">The Knowledge Node ID.</param>
        /// <param name="from">First day (yyyy-MM-dd).</param>
        /// <param name="to">Last day (yyyy-MM-dd). Defaults to today.</param>
        /// <response code="200">The node's tracking.</response>
        /// <response code="400">Invalid range.</response>
        /// <response code="404">Knowledge Node not found.</response>
        [HttpGet("knowledge-node/{nodeId}")]
        public IActionResult GetNodeSummary(int nodeId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to)
        {
            if (IsDemo)
            {
                DateOnly end = to ?? AppClock.Today;
                DateOnly start = from ?? end.AddDays(-(TrackingService.DefaultSummaryDays - 1));
                var (fromTime, toTime) = TrackingService.DayBounds(start, end);
                var demo = DemoTracking.NodeSummary(nodeId, start, end, fromTime, toTime, null);
                return demo == null
                    ? NotFound(new { message = $"Demo Knowledge Node with ID {nodeId} not found." })
                    : Ok(demo);
            }

            return Run(() =>
            {
                var summary = _trackingService.GetNodeSummary(nodeId, from, to);
                return summary == null
                    ? NotFound(new { message = $"Knowledge Node with ID {nodeId} not found." })
                    : Ok(summary);
            });
        }

        /* ===================== HELPERS ===================== */

        // Writes are rate limited and blocked in demo mode.
        private IActionResult RunUpdate(Func<IActionResult> action)
        {
            if (IsDemo)
                return StatusCode(403, new { message = "Update operations are disabled in demo mode." });

            return Run(action);
        }

        private IActionResult Run(Func<IActionResult> action)
        {
            if (!HttpMethods.IsGet(Request.Method) && !RateLimiter.IsAllowed(HttpContext))
                return StatusCode(429, new { message = "Rate limit exceeded. Try again later." });

            try
            {
                return action();
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { message = ex.Message });
            }
            catch (Exception)
            {
                return StatusCode(500, new { message = "An unexpected error occurred." });
            }
        }
    }
}
