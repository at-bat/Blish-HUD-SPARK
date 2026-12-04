using Blish_HUD;
using Newtonsoft.Json;
using Blish_HUD.Modules.Managers;
using rp.spark.Models;
using System;
using System.Collections.Generic;
using System.IO;

namespace rp.spark.Services
{
    public class GlobalOocInfoStore
    {
        private static readonly Logger Logger = Logger.GetLogger<GlobalOocInfoStore>();

        private readonly string _path;
        private readonly string _playerInformationPath;
        private readonly object _storeLock = new object();
        private Dictionary<string, string> _entries;
        private Dictionary<string, ProfilePlayerInformation> _playerInformationEntries;

        public event Action<string> GlobalOocInfoChanged;

        public GlobalOocInfoStore(DirectoriesManager directoriesManager)
        {
            var sparkDirectory = directoriesManager.GetFullDirectoryPath("spark");
            _path = Path.Combine(sparkDirectory, "global-ooc-info.json");
            _playerInformationPath = Path.Combine(sparkDirectory, "global-player-information.json");

            FileStore.EnsureDirectory(sparkDirectory, Logger, "SPARK");
        }

        public string Get(string accountName, string accountId = "")
        {
            var key = AccountIdentity.GetKey(accountId, accountName);

            if (string.IsNullOrWhiteSpace(key))
                return string.Empty;

            lock (_storeLock)
            {
                EnsureLoaded();

                if (!_entries.ContainsKey(key))
                    key = NormalizeAccountName(accountName);

                return _entries.TryGetValue(key, out var value)
                    ? value ?? string.Empty
                    : string.Empty;
            }
        }

        public void Save(string accountName, string outOfCharacterInfo, string accountId = "")
        {
            var key = AccountIdentity.GetKey(accountId, accountName);

            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException("Cannot save global OOC information without an account name.");

            var value = outOfCharacterInfo?.Trim() ?? string.Empty;

            if (value.Length > ProfileLimits.MaxOutOfCharacterInfoLength)
                throw new InvalidOperationException(
                    $"Global OOC information must be {ProfileLimits.MaxOutOfCharacterInfoLength} characters or fewer.");

            lock (_storeLock)
            {
                EnsureLoaded();

                if (_entries.TryGetValue(key, out var existing)
                    && string.Equals(existing ?? string.Empty, value, StringComparison.Ordinal))
                    return;

                var updatedEntries = new Dictionary<string, string>(
                    _entries,
                    StringComparer.OrdinalIgnoreCase)
                {
                    [key] = value
                };
                if (!string.IsNullOrWhiteSpace(accountName))
                    updatedEntries[NormalizeAccountName(accountName)] = value;

                if (!FileStore.TryWrite(_path, updatedEntries, Logger, "SPARK global OOC information"))
                    throw new InvalidOperationException(
                        "Could not save global OOC information. Check file permissions and try again.");

                _entries = updatedEntries;
            }

            GlobalOocInfoChanged?.Invoke(NormalizeAccountName(accountName));
        }

        public string GetEffective(CharacterProfile profile)
        {
            if (profile == null)
                return string.Empty;

            return profile.UseGlobalOutOfCharacterInfo
                ? Get(profile.AccountName, profile.AccountId)
                : profile.OutOfCharacterInfo?.Trim() ?? string.Empty;
        }

        public ProfilePlayerInformation GetPlayerInformation(string accountName, string accountId = "")
        {
            var key = AccountIdentity.GetKey(accountId, accountName);
            if (string.IsNullOrWhiteSpace(key))
                return new ProfilePlayerInformation();

            lock (_storeLock)
            {
                EnsurePlayerInformationLoaded();
                if (!_playerInformationEntries.ContainsKey(key))
                    key = NormalizeAccountName(accountName);

                if (_playerInformationEntries.TryGetValue(key, out var information) && information != null)
                    return information.Copy();

                return new ProfilePlayerInformation();
            }
        }

        public void SavePlayerInformation(string accountName, ProfilePlayerInformation information, string accountId = "")
        {
            var key = AccountIdentity.GetKey(accountId, accountName);
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException("Cannot save shared Player Information without an account name.");

            var value = (information ?? new ProfilePlayerInformation()).Copy();
            var validation = new ProfileValidationResult();
            ProfileValidator.ValidatePlayerInformation(value, validation);
            if (!validation.IsValid)
                throw new InvalidOperationException(string.Join(Environment.NewLine, validation.Errors));

            lock (_storeLock)
            {
                EnsurePlayerInformationLoaded();
                if (_playerInformationEntries.TryGetValue(key, out var existing)
                    && existing != null
                    && string.Equals(JsonConvert.SerializeObject(existing.Copy()), JsonConvert.SerializeObject(value), StringComparison.Ordinal))
                    return;

                var entries = new Dictionary<string, ProfilePlayerInformation>(_playerInformationEntries, StringComparer.OrdinalIgnoreCase);
                entries[key] = value;
                if (!string.IsNullOrWhiteSpace(accountName))
                    entries[NormalizeAccountName(accountName)] = value;
                if (!FileStore.TryWrite(_playerInformationPath, entries, Logger, "SPARK shared Player Information"))
                    throw new InvalidOperationException("Could not save shared Player Information. Check file permissions and try again.");

                _playerInformationEntries = entries;
            }

            GlobalOocInfoChanged?.Invoke(NormalizeAccountName(accountName));
        }

        public ProfileDetails GetEffectiveDetails(CharacterProfile profile)
        {
            if (profile?.UseGlobalPlayerInformation != true)
                return profile?.Details;

            var details = new ProfileDetails();
            if (profile.Details != null)
                details = JsonConvert.DeserializeObject<ProfileDetails>(JsonConvert.SerializeObject(profile.Details));

            details.PlayerInformation = GetPlayerInformation(profile.AccountName, profile.AccountId);
            return details;
        }

        public void MigrateAccount(PlayerState state)
        {
            if (state == null || !state.IsCharacterApiVerified || AccountIdentity.NormalizeId(state.AccountId).Length == 0)
                return;

            var nameKey = NormalizeAccountName(state.AccountName);
            var idKey = AccountIdentity.GetKey(state.AccountId, state.AccountName);
            lock (_storeLock)
            {
                EnsureLoaded();
                if (!_entries.ContainsKey(idKey) && _entries.TryGetValue(nameKey, out var text))
                {
                    var entries = new Dictionary<string, string>(_entries, StringComparer.OrdinalIgnoreCase);
                    entries[idKey] = text;
                    if (FileStore.TryWrite(_path, entries, Logger, "SPARK global OOC information"))
                        _entries = entries;
                }

                EnsurePlayerInformationLoaded();
                if (!_playerInformationEntries.ContainsKey(idKey) && _playerInformationEntries.TryGetValue(nameKey, out var information))
                {
                    var entries = new Dictionary<string, ProfilePlayerInformation>(_playerInformationEntries, StringComparer.OrdinalIgnoreCase);
                    entries[idKey] = information;
                    if (FileStore.TryWrite(_playerInformationPath, entries, Logger, "SPARK shared Player Information"))
                        _playerInformationEntries = entries;
                }
            }
        }

        private void EnsurePlayerInformationLoaded()
        {
            if (_playerInformationEntries != null)
                return;

            var entries = FileStore.ReadFile<Dictionary<string, ProfilePlayerInformation>>(_playerInformationPath, Logger, "SPARK shared Player Information");
            _playerInformationEntries = new Dictionary<string, ProfilePlayerInformation>(StringComparer.OrdinalIgnoreCase);
            if (entries != null)
                _playerInformationEntries = new Dictionary<string, ProfilePlayerInformation>(entries, StringComparer.OrdinalIgnoreCase);
        }

        private void EnsureLoaded()
        {
            if (_entries != null)
                return;

            var entries = FileStore.ReadFile<Dictionary<string, string>>(
                _path,
                Logger,
                "SPARK global OOC information");

            _entries = entries == null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(entries, StringComparer.OrdinalIgnoreCase);
        }

        private static string NormalizeAccountName(string accountName)
        {
            return accountName?.Trim().ToLowerInvariant() ?? string.Empty;
        }
    }
}
