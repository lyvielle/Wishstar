using Wishstar.Extensions;
using Wishstar.Models;

namespace Wishstar.Services {
    /// <summary>
    /// The logged-in user for the current prerender request or interactive circuit. Resolved once from the
    /// login cookie of the request that created the scope.
    /// </summary>
    public class UserSession(IHttpContextAccessor httpContextAccessor) {
        private bool _Resolved;
        private User? _User;

        public User? User {
            get {
                if (!_Resolved) {
                    _User = httpContextAccessor.HttpContext?.Request.GetCurrentUser();
                    _Resolved = true;
                }

                return _User;
            }
        }

        public bool IsLoggedIn => User != null;

        private List<User>? _OtherUsers;

        /// <summary>The other accounts this browser is signed in to (see <see cref="AuthTokens.ReadOthers"/>).</summary>
        public List<User> OtherUsers => _OtherUsers ??= httpContextAccessor.HttpContext?.Request is { } request && User != null
            ? AuthTokens.ReadOthers(request).Select(a => a.User).Where(u => u.UserId != User.UserId).ToList()
            : [];
    }
}
