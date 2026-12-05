using System.Text.Json.Serialization;

namespace Wishstar.Configs {
    public class RegistrationConfig : IConfig {
        private static readonly ConfigLoader<RegistrationConfig> _Loader = new("registration.json", AppConfig.ConfigBasePath);
        private static readonly object _Sync = new();

        /// <summary>New accounts must be approved by an admin before they can log in.</summary>
        [JsonInclude]
        public bool RequireApproval { get; set; }

        /// <summary>Only logged-in users can see the wishlist (and its images).</summary>
        [JsonInclude]
        public bool PrivateServer { get; set; }

        /// <summary>Unused one-time invite codes.</summary>
        [JsonInclude]
        public List<string> InviteCodes { get; set; } = [];

        public void Save() {
            lock (_Sync) {
                _Loader.SaveConfig();
            }
        }

        public void TryCleanConfig() { }

        public static RegistrationConfig Load() {
            lock (_Sync) {
                return _Loader.LoadConfig();
            }
        }
    }
}
