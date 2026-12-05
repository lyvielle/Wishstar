namespace Wishstar.Models {
    public class User(int userId, string username, string email, string token, CurrencyType preferredCurrency) {
        public int UserId { get; set; } = userId;
        public string Username { get; set; } = username;
        public string Email { get; set; } = email;
        public string Token { get; set; } = token;
        public CurrencyType PreferredCurrency { get; set; } = preferredCurrency;
        public bool IsAdmin { get; set; }
        /// <summary>"en" or "de"; null follows the browser language.</summary>
        public string? Language { get; set; }
        // Missing in users.json written before registration existed: those accounts stay enabled.
        public bool IsApproved { get; set; } = true;

        /// <summary>How users appear in the logs.</summary>
        public override string ToString() => $"{Username} ({UserId})";

        public static User CreateDefault() {
            return new User(IdGenerator.GetNumericalId(), string.Empty, string.Empty, string.Empty, CurrencyType.EUR);
        }
    }
}