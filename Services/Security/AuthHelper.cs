using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace Knowledge_Center_API.Services.Security
{
    public class AuthHelper
    {
        // Simulating a fake create result in demo mode
        public static IActionResult? HandleDemoCreate<T>(ClaimsPrincipal user, Func<T> fakeObjectFactory)
        {
            if (user.IsDemo())
            {
                var fakeResult = fakeObjectFactory();
                return new OkObjectResult(fakeResult);
            }

            return null; // Caller must continue with real logic
        }
    }
}
