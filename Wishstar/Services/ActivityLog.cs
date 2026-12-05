using Microsoft.Extensions.Logging.Abstractions;

namespace Wishstar.Services {
    /// <summary>
    /// What users do (wishes, vendors, categories, admin changes), logged under one category,
    /// "Wishstar.Activity", so it is easy to filter. Users are written as "name (id)" via <see cref="Models.User.ToString"/>.
    /// </summary>
    public static class ActivityLog {
        public static ILogger Log { get; private set; } = NullLogger.Instance;

        public static void Initialize(ILoggerFactory factory) {
            Log = factory.CreateLogger("Wishstar.Activity");
        }

        /// <summary>"name: old → new" for every field that changed, or "nothing changed".</summary>
        public static string Changes(params (string Field, object? Old, object? New)[] fields) {
            var changed = fields.Where(f => !Equals(f.Old, f.New)).Select(f => $"{f.Field}: {Show(f.Old)} → {Show(f.New)}").ToList();
            return changed.Count > 0 ? string.Join(", ", changed) : "nothing changed";
        }

        private static string Show(object? value) => value switch {
            null => "–",
            string s when s.Length == 0 => "–",
            string s => $"\"{(s.Length > 80 ? s[..80] + "…" : s)}\"",
            _ => value.ToString() ?? "–"
        };
    }
}
