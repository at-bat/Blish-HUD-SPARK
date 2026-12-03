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

        public static string GetKey(string accountId, string accountName)
        {
            if (!string.IsNullOrWhiteSpace(accountId))
            {
                var id = NormalizeId(accountId);
                if (id.Length == 0)
                    throw new InvalidOperationException("Account ID is invalid.");

                return "id:" + id;
            }

            return accountName?.Trim().ToLowerInvariant() ?? string.Empty;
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