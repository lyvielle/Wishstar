using System.Net.Mail;
using System.Security.Cryptography;
using Wishstar.Configs;
using Wishstar.Models;

using static Wishstar.Services.Text;

namespace Wishstar.Services {
    public readonly record struct RegistrationResult(bool Success, string? Error, User? User);

    /// <summary>Invite codes, sign-up and admin approval of new accounts.</summary>
    public static class RegistrationService {
        public const int CodeLength = 5;
        public const int MinPasswordLength = 8;
        public const int MaxUsernameLength = 50;
        private const int MaxEmailLength = 254;
        // No 0/O, 1/I/L: codes are read out loud and typed on phones.
        private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

        private static readonly object _Sync = new();
        private static RegistrationConfig Config => RegistrationConfig.Load();
        private static WishDatabase Db => WishDatabase.Load();

        /// <summary>The very first account needs no invite code and becomes the admin.</summary>
        public static bool IsFirstUser => !Db.GetUsers().Any(u => u.IsAdmin || PasswordHasher.IsUsableHash(u.Token));

        public static bool RequireApproval {
            get => Config.RequireApproval;
            set {
                lock (_Sync) {
                    Config.RequireApproval = value;
                    Config.Save();
                }
            }
        }

        public static bool PrivateServer {
            get => Config.PrivateServer;
            set {
                lock (_Sync) {
                    Config.PrivateServer = value;
                    Config.Save();
                }
            }
        }

        public static bool LinkPreviews {
            get => Config.LinkPreviews;
            set {
                lock (_Sync) {
                    Config.LinkPreviews = value;
                    Config.Save();
                }
            }
        }

        public static bool WishesForOthers {
            get => Config.WishesForOthers;
            set {
                lock (_Sync) {
                    Config.WishesForOthers = value;
                    Config.Save();
                }
            }
        }

        public static string[] GetInviteCodes() {
            lock (_Sync) {
                return [.. Config.InviteCodes];
            }
        }

        public static string CreateInviteCode() {
            lock (_Sync) {
                string code;
                do {
                    code = RandomNumberGenerator.GetString(CodeAlphabet, CodeLength);
                } while (Config.InviteCodes.Contains(code));

                Config.InviteCodes.Add(code);
                Config.Save();
                return code;
            }
        }

        public static void DeleteInviteCode(string code) {
            lock (_Sync) {
                if (Config.InviteCodes.Remove(code)) {
                    Config.Save();
                }
            }
        }

        public static RegistrationResult Register(string? inviteCode, string? username, string? email, string? password) {
            username = username?.Trim() ?? string.Empty;
            email = email?.Trim() ?? string.Empty;
            string code = (inviteCode ?? string.Empty).Trim().ToUpperInvariant();

            if (username.Length == 0 || username.Length > MaxUsernameLength) {
                return Fail(T("Please enter a name (up to {0} characters).", MaxUsernameLength));
            }

            if (email.Length > MaxEmailLength || !MailAddress.TryCreate(email, out _)) {
                return Fail(T("Please enter a valid email address."));
            }

            if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength) {
                return Fail(T("The password must be at least {0} characters long.", MinPasswordLength));
            }

            // Hash outside the lock: it takes a moment.
            string hash = PasswordHasher.Hash(password);

            lock (_Sync) {
                bool first = IsFirstUser;
                if (!first && !Config.InviteCodes.Contains(code)) {
                    return Fail(T("This invite code is not valid (anymore)."));
                }

                if (Db.GetUserByEmail(email) != null) {
                    return Fail(T("An account with this email address already exists."));
                }

                var user = new User(IdGenerator.GetNumericalId(), username, email, hash, CurrencyType.EUR);
                user.IsAdmin = first;
                user.IsApproved = first || !Config.RequireApproval;

                if (!first) {
                    Config.InviteCodes.Remove(code);
                    Config.Save();
                }

                Db.AddUser(user);
                return new RegistrationResult(true, null, user);
            }
        }

        public static User[] GetPendingUsers() => [.. Db.GetUsers().Where(u => !u.IsApproved)];

        public static void Approve(int userId) => Db.SetApproved(userId, true);

        /// <summary>Removes an account that was never approved (it cannot own any wishes yet).</summary>
        public static void Decline(int userId) {
            if (Db.GetUserById(userId) is { IsApproved: false } user) {
                Db.DeleteUser(user);
            }
        }

        private static RegistrationResult Fail(string error) => new(false, error, null);
    }
}
