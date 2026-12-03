using System;

namespace rp.spark.Services
{
    // Migrating SPARK to utilize Account IDs instead of Account Names (as they can be changed)
    // Later on, IDs will be used solely without name fallbacks.
    internal static class AccountIdentity
    {
        public static string NormalizeId(string accountId)
        {
            if (!Guid.TryParse(accountId?.Trim(), out var id) || id == Guid.Empty)
                return string.Empty;

            return id.ToString("D");
        }

        public static bool Matches(string accountId, string accountName, string otherAccountId, string otherAccountName)
        {
            var firstId = NormalizeId(accountId);
            var secondId = NormalizeId(otherAccountId);

            if (!string.IsNullOrWhiteSpace(accountId) && firstId.Length == 0)
                return false;
            if (!string.IsNullOrWhiteSpace(otherAccountId) && secondId.Length == 0)
                return false;
            if (firstId.Length > 0 && secondId.Length > 0)
                return string.Equals(firstId, secondId, StringComparison.Ordinal);

            return !string.IsNullOrWhiteSpace(accountName)
                && !string.IsNullOrWhiteSpace(otherAccountName)
                && string.Equals(accountName.Trim(), otherAccountName.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }
}