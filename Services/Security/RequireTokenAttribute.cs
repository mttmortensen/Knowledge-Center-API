using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Knowledge_Center_API.Services.Security
{
    /// <summary>
    /// Requires a signed-in session: a passkey sign-in or a demo session. The cookie
    /// authentication middleware (Program.cs) has already checked the cookie and
    /// that its passkey still exists by the time this runs.
    /// </summary>
    public class RequireTokenAttribute : ActionFilterAttribute
    {
        public override void OnActionExecuting(ActionExecutingContext context)
        {
            if (context.HttpContext.User.Identity?.IsAuthenticated != true)
                context.Result = new UnauthorizedObjectResult(new { message = "Not signed in." });
        }
    }
}
