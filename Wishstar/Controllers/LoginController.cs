using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wishstar.Extensions;
using Wishstar.Models;
using Wishstar.Services;

using static Wishstar.Services.Text;

namespace Wishstar.Controllers {
    [ApiController]
    [Route("/api")]
    public class LoginController(ILogger<LoginController> logger) : ControllerBase {
        private readonly ILogger<LoginController> _Logger = logger;

        public record class LoginRequest(string? Email, string? Password);

        [HttpPost("login")]
        [EnableRateLimiting(RateLimitPolicies.Login)]
        public IActionResult Login([FromBody] LoginRequest request) {
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password)) {
                return BadRequest(T("Email and password are required"));
            }

            var database = WishDatabase.Load();
            User? user = database.GetUserByEmail(request.Email);
            if (user == null) {
                PasswordHasher.SimulateVerify();
                _Logger.LogWarning("Failed login attempt (unknown email) from {Ip}", HttpContext.Connection.RemoteIpAddress);
                return Unauthorized(T("Invalid email or password"));
            }

            if (!PasswordHasher.Verify(request.Password, user.Token, out bool needsRehash)) {
                _Logger.LogWarning("Failed login attempt for user {UserId} from {Ip}", user.UserId, HttpContext.Connection.RemoteIpAddress);
                return Unauthorized(T("Invalid email or password"));
            }

            if (!user.IsApproved) {
                return StatusCode(StatusCodes.Status403Forbidden, T("Your account is waiting for approval by an admin."));
            }

            if (needsRehash) {
                database.SetPasswordHash(user.UserId, PasswordHasher.Hash(request.Password));
                _Logger.LogInformation("Upgraded password hash of user {UserId} to PBKDF2", user.UserId);
            }

            SignIn(user);
            DeleteLegacyCookies();

            _Logger.LogInformation("User {UserId} logged in", user.UserId);
            return Ok();
        }

        public record class RegisterRequest(string? InviteCode, string? Username, string? Email, string? Password, string? PasswordConfirm);

        [HttpPost("register")]
        [EnableRateLimiting(RateLimitPolicies.Login)]
        public IActionResult Register([FromBody] RegisterRequest request) {
            if (request.Password != request.PasswordConfirm) {
                return BadRequest(T("The passwords don't match."));
            }

            var result = RegistrationService.Register(request.InviteCode, request.Username, request.Email, request.Password);
            if (!result.Success || result.User is not { } user) {
                _Logger.LogWarning("Failed registration from {Ip}: {Error}", HttpContext.Connection.RemoteIpAddress, result.Error);
                return BadRequest(result.Error);
            }

            _Logger.LogInformation("User {UserId} registered (admin: {IsAdmin}, approved: {IsApproved})", user.UserId, user.IsAdmin, user.IsApproved);
            if (user.IsApproved) {
                SignIn(user);
            }

            return Ok(new { approved = user.IsApproved });
        }

        public record class SwitchRequest(int UserId);

        /// <summary>Makes another signed-in account of this browser the active one; the current one stays signed in.</summary>
        [HttpPost("account/switch")]
        public IActionResult Switch([FromBody] SwitchRequest request) {
            var others = AuthTokens.ReadOthers(Request);
            var target = others.Find(a => a.User.UserId == request.UserId);
            if (target.Token == null) {
                return NotFound();
            }

            others.Remove(target);
            if (CurrentAccount() is { } current) {
                others.Insert(0, current);
            }

            AuthTokens.WriteOthers(Response, others.Where(a => a.User.UserId != target.User.UserId).Select(a => a.Token));
            Response.Cookies.Append(AppConfig.AuthCookieName, target.Token, AuthTokens.CreateCookieOptions());
            return Ok();
        }

        /// <summary>Logs out of the active account; if other accounts are signed in, the most recent one takes over.</summary>
        [HttpPost("logout")]
        public IActionResult Logout() {
            var others = AuthTokens.ReadOthers(Request);
            if (others.Count > 0) {
                Response.Cookies.Append(AppConfig.AuthCookieName, others[0].Token, AuthTokens.CreateCookieOptions());
            } else {
                Response.Cookies.Delete(AppConfig.AuthCookieName, new CookieOptions { Path = "/", Secure = true, SameSite = SameSiteMode.Strict });
            }

            AuthTokens.WriteOthers(Response, others.Skip(1).Select(a => a.Token));
            DeleteLegacyCookies();
            return Ok();
        }

        /// <summary>Signs in as <paramref name="user"/>, keeping the previously active account signed in for switching.</summary>
        private void SignIn(User user) {
            var others = AuthTokens.ReadOthers(Request);
            if (CurrentAccount() is { } current) {
                others.Insert(0, current);
            }

            // Most recent first, so when all slots are taken the oldest account is signed out.
            AuthTokens.WriteOthers(Response, others.Where(a => a.User.UserId != user.UserId).Select(a => a.Token));
            Response.Cookies.Append(AppConfig.AuthCookieName, AuthTokens.Create(user), AuthTokens.CreateCookieOptions());
        }

        private (string Token, User User)? CurrentAccount() {
            return Request.GetCurrentUser() is { } user && Request.Cookies.TryGetValue(AppConfig.AuthCookieName, out string? token)
                ? (token, user)
                : null;
        }

        private void DeleteLegacyCookies() {
            Response.Cookies.Delete("token", new CookieOptions { Path = "/" });
            Response.Cookies.Delete("uid", new CookieOptions { Path = "/" });
        }
    }

    public static class RateLimitPolicies {
        public const string Login = "login";
        public const string Upload = "upload";
    }
}
