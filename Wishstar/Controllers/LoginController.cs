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
            if (Request.TryValidateLogin(out _, out User? currentUser) && currentUser != null) {
                return Ok();
            }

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

            Response.Cookies.Append(AppConfig.AuthCookieName, AuthTokens.Create(user), AuthTokens.CreateCookieOptions());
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
                Response.Cookies.Append(AppConfig.AuthCookieName, AuthTokens.Create(user), AuthTokens.CreateCookieOptions());
            }

            return Ok(new { approved = user.IsApproved });
        }

        [HttpPost("logout")]
        public IActionResult Logout() {
            Response.Cookies.Delete(AppConfig.AuthCookieName, new CookieOptions { Path = "/", Secure = true, SameSite = SameSiteMode.Strict });
            DeleteLegacyCookies();
            return Ok();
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
