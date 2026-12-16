using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Wishstar.Models;

namespace Wishstar.Services {
    /// <summary>
    /// Creates and validates the login cookie. The payload is encrypted and authenticated with ASP.NET
    /// Data Protection (keys persisted in the data volume), so it cannot be forged or tampered with.
    /// It carries a stamp derived from the stored password hash: changing a password logs out every session.
    /// </summary>
    public static class AuthTokens {
        private static ITimeLimitedDataProtector? _Protector;

        private static ITimeLimitedDataProtector Protector =>
            _Protector ?? throw new InvalidOperationException("AuthTokens has not been initialized.");

        public static void Initialize(IDataProtectionProvider provider) {
            _Protector = provider.CreateProtector("Wishstar.Auth.v2").ToTimeLimitedDataProtector();
        }

        public static string Create(User user) {
            long issued = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return Protector.Protect($"{user.UserId}|{GetStamp(user)}|{issued}", AppConfig.AuthLifetime);
        }

        public static bool TryValidate(string? token, out User? user, out DateTimeOffset issuedAt) {
            user = null;
            issuedAt = default;
            if (string.IsNullOrWhiteSpace(token)) {
                return false;
            }

            string payload;
            try {
                payload = Protector.Unprotect(token, out _);
            } catch (CryptographicException) {
                return false;
            }

            string[] parts = payload.Split('|');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int userId) || !long.TryParse(parts[2], out long issued)) {
                return false;
            }

            User? candidate = WishDatabase.Load().GetUserById(userId);
            // Not (yet) approved by an admin: no session, even with an otherwise valid cookie.
            if (candidate == null || !candidate.IsApproved) {
                return false;
            }

            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(parts[1]), Encoding.ASCII.GetBytes(GetStamp(candidate)))) {
                return false;
            }

            user = candidate;
            issuedAt = DateTimeOffset.FromUnixTimeSeconds(issued);
            return true;
        }

        /// <summary>How many accounts one browser can stay signed in to (the active one plus the others).</summary>
        public const int MaxAccounts = 3;

        /// <summary>
        /// The other signed-in accounts of this browser (for one-click switching), from a second cookie holding their
        /// tokens separated by '.' (not part of the base64url alphabet). Invalid or expired tokens are dropped.
        /// </summary>
        public static List<(string Token, User User)> ReadOthers(HttpRequest request) {
            var result = new List<(string Token, User User)>();
            if (!request.Cookies.TryGetValue(AppConfig.AccountsCookieName, out string? value)) {
                return result;
            }

            foreach (string token in value.Split('.', StringSplitOptions.RemoveEmptyEntries).Take(MaxAccounts)) {
                if (TryValidate(token, out User? user, out _) && user != null && result.All(a => a.User.UserId != user.UserId)) {
                    result.Add((token, user));
                }
            }

            return result;
        }

        public static void WriteOthers(HttpResponse response, IEnumerable<string> tokens) {
            string value = string.Join('.', tokens.Take(MaxAccounts - 1));
            if (value.Length == 0) {
                response.Cookies.Delete(AppConfig.AccountsCookieName, new CookieOptions { Path = "/", Secure = true, SameSite = SameSiteMode.Lax });
            } else {
                response.Cookies.Append(AppConfig.AccountsCookieName, value, CreateCookieOptions());
            }
        }

        public static CookieOptions CreateCookieOptions() {
            return new CookieOptions {
                HttpOnly = true,
                Secure = true,
                // Not Strict: Android sends no Strict cookies when the installed app is opened from the home screen.
                // Lax still keeps them off other sites' POSTs, API calls and the Blazor socket.
                SameSite = SameSiteMode.Lax,
                Path = "/",
                IsEssential = true,
                Expires = DateTimeOffset.UtcNow.Add(AppConfig.AuthLifetime)
            };
        }

        private static string GetStamp(User user) {
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user.Token)))[..16];
        }
    }
}
