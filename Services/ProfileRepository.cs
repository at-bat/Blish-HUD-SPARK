using Blish_HUD.Modules.Managers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Blish_HUD;
using rp.spark.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace rp.spark.Services
{
    // Small class for importing profiles from your other characters on your account with profiles
    public class ProfileImportGroup
    {
        public string CharacterName { get; set; } = string.Empty;

        public List<CharacterProfile> Profiles { get; set; } = new List<CharacterProfile>();
    }

    public class ProfileRepository
    {
        private static readonly Logger Logger = Logger.GetLogger<ProfileRepository>();

        private readonly string _sparkDirectory;
        private readonly string _profilesDirectory;
        private readonly string _activeProfilesPath;
        private readonly ProfileValidator _validator;
        private readonly object _cacheLock = new object();
        private Dictionary<string, CharacterProfile> _profilesByIdCache;
        private readonly Dictionary<string, string> _profilePathsById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, string> _activeProfilesCache;
        private readonly HashSet<string> _migratedAccounts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public event Action<CharacterProfile> ProfileSaved;
        public event Action<string, string, string> ActiveProfileChanged;

        public ProfileRepository(DirectoriesManager directoriesManager, ProfileValidator validator)
        {
            _validator = validator;
            _sparkDirectory = directoriesManager.GetFullDirectoryPath("spark");
            _profilesDirectory = Path.Combine(_sparkDirectory, "profiles");
            _activeProfilesPath = Path.Combine(_sparkDirectory, "active-profiles.json");

            FileStore.EnsureDirectory(_sparkDirectory, Logger, "SPARK");
            FileStore.EnsureDirectory(_profilesDirectory, Logger, "SPARK profile");
        }

        public IReadOnlyList<CharacterProfile> LoadAll()
        {
            lock (_cacheLock)
            {
                return GetProfileCacheLocked()
                    .Values
                    .Select(CloneProfile)
                    .Where(profile => profile != null)
                    .ToList();
            }
        }

        public IReadOnlyList<CharacterProfile> ListForCharacter(string accountName, string officialCharacterName, string accountId = "")
        {
            if (string.IsNullOrWhiteSpace(officialCharacterName))
                return new List<CharacterProfile>();

            var normalizedCharacterName = officialCharacterName.Trim();
            var normalizedAccountName = accountName?.Trim() ?? string.Empty;

            return LoadAll()
                .Where(profile => IsSameCharacter(profile, normalizedAccountName, normalizedCharacterName, accountId))
                .OrderBy(profile => profile.ProfileName)
                .ThenByDescending(profile => profile.UpdatedAt)
                .ToList();
        }

        public IReadOnlyList<ProfileImportGroup> ListImports(string accountName, string currentCharacterName, string accountId = "")
        {
            if (string.IsNullOrWhiteSpace(accountName) || string.IsNullOrWhiteSpace(currentCharacterName))
                return new List<ProfileImportGroup>();

            var cleanAccount = accountName.Trim();
            var cleanCharacter = currentCharacterName.Trim();

            return LoadAll()
                .Where(profile => CanImport(profile, cleanAccount, cleanCharacter, accountId))
                .GroupBy(profile => profile.CharacterName.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(group => new ProfileImportGroup
                {
                    CharacterName = group.Key,
                    Profiles = group
                        .OrderBy(profile => ProfileName(profile), StringComparer.OrdinalIgnoreCase)
                        .ThenByDescending(profile => profile.UpdatedAt)
                        .Select(CloneProfile)
                        .ToList()
                })
                .OrderBy(group => group.CharacterName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public CharacterProfile Load(string profileId)
        {
            if (string.IsNullOrWhiteSpace(profileId))
                return null;

            lock (_cacheLock)
            {
                return GetProfileCacheLocked().TryGetValue(profileId.Trim(), out var profile)
                    ? CloneProfile(profile)
                    : null;
            }
        }

        public CharacterProfile LoadForCharacter(string officialCharacterName)
        {
            if (string.IsNullOrWhiteSpace(officialCharacterName))
                return null;

            return LoadAll()
                .Where(profile => string.Equals(
                    profile.CharacterName?.Trim(),
                    officialCharacterName.Trim(),
                    StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(profile => profile.UpdatedAt)
                .FirstOrDefault();
        }

        public CharacterProfile LoadActiveForCharacter(string accountName, string officialCharacterName, string accountId = "")
        {
            var profileId = GetActiveProfileId(accountName, officialCharacterName, accountId);
            if (string.IsNullOrWhiteSpace(profileId))
                return null;

            return Load(profileId);
        }

        // Store profiles by account+character whenever possible.
        // Character only is a fallback for moments where account API data isn't loaded or unavailable.
        public string GetActiveProfileId(string accountName, string officialCharacterName, string accountId = "")
        {
            if (string.IsNullOrWhiteSpace(officialCharacterName))
                return string.Empty;

            var activeProfiles = LoadActiveProfiles();
            var keys = new[]
            {
                GetActiveProfileKey(accountName, officialCharacterName, accountId),
                GetActiveProfileKey(accountName, officialCharacterName),
                CharacterKey(officialCharacterName)
            };

            foreach (var key in keys.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (activeProfiles.TryGetValue(key, out var profileId)
                    && IsSameCharacter(Load(profileId), accountName, officialCharacterName, accountId))
                    return profileId;
            }

            return string.Empty;
        }

        public void SetActiveProfile(string accountName, string officialCharacterName, string profileId, string accountId = "")
        {
            if (string.IsNullOrWhiteSpace(officialCharacterName))
                throw new InvalidOperationException("Cannot set an active profile without a character name.");

            var profile = Load(profileId);
            if (!IsSameCharacter(profile, accountName, officialCharacterName, accountId))
                throw new InvalidOperationException("Cannot set an active profile for a different character or account.");

            var ownerId = TextUtil.FirstNonEmpty(accountId, profile.AccountId);
            UpdateActive(activeProfiles =>
            {
                activeProfiles[GetActiveProfileKey(accountName, officialCharacterName, ownerId)] = profileId;
                activeProfiles[CharacterKey(officialCharacterName)] = profileId;
                if (!string.IsNullOrWhiteSpace(accountName))
                    activeProfiles[GetActiveProfileKey(accountName, officialCharacterName)] = profileId;
                return true;
            });

            ActiveProfileChanged?.Invoke(accountName, officialCharacterName, profileId);
        }

        public void ClearActiveProfile(string accountName, string officialCharacterName, string accountId = "")
        {
            if (string.IsNullOrWhiteSpace(officialCharacterName))
                return;

            var removed = UpdateActive(activeProfiles =>
            {
                if (string.IsNullOrWhiteSpace(accountId) && string.IsNullOrWhiteSpace(accountName))
                    return activeProfiles.Remove(CharacterKey(officialCharacterName));

                var keys = activeProfiles
                    .Where(entry => IsSameCharacter(Load(entry.Value), accountName, officialCharacterName, accountId))
                    .Select(entry => entry.Key).ToList();

                foreach (var key in keys)
                    activeProfiles.Remove(key);
                return keys.Count > 0;
            });

            if (removed)
                ActiveProfileChanged?.Invoke(accountName, officialCharacterName, string.Empty);
        }

        public CharacterProfile Duplicate(CharacterProfile sourceProfile, string profileName)
        {
            if (sourceProfile == null)
                throw new InvalidOperationException("No profile selected to duplicate.");

            var duplicate = CloneProfile(sourceProfile);

            duplicate.ProfileId = Guid.NewGuid().ToString();
            duplicate.ProfileName = string.IsNullOrWhiteSpace(profileName)
                ? $"{ProfileName(sourceProfile)} Copy"
                : profileName.Trim();
            duplicate.CreatedAt = DateTime.UtcNow;
            duplicate.UpdatedAt = DateTime.UtcNow;

            Save(duplicate);

            return duplicate;
        }

        public CharacterProfile Import(CharacterProfile sourceProfile, PlayerState targetState)
        {
            if (sourceProfile == null)
                throw new InvalidOperationException("No profile selected to import.");

            if (targetState == null 
                || !targetState.CanEditProfile
                || string.IsNullOrWhiteSpace(targetState.AccountName)
                || !targetState.IsCharacterApiVerified)
                throw new InvalidOperationException("Cannot import profiles until SPARK syncs your current character.");

            if (!CanImport(sourceProfile, targetState.AccountName, targetState.OfficialCharacterName, targetState.AccountId))
                throw new InvalidOperationException("This profile cannot be imported for the current account.");

            var imported = CloneProfile(sourceProfile);
            imported.ProfileId = Guid.NewGuid().ToString();
            imported.ProfileName = GetImportName(ProfileName(sourceProfile), targetState);
            ApplyImportTarget(imported, targetState);
            imported.CreatedAt = DateTime.UtcNow;
            imported.UpdatedAt = DateTime.UtcNow;

            Save(imported);
            return imported;
        }

        public void Delete(string profileId)
        {
            if (string.IsNullOrWhiteSpace(profileId))
                return;

            var normalizedProfileId = profileId.Trim();
            CharacterProfile profile;
            bool removed;
            bool wasActive;

            lock (_cacheLock)
            {
                profile = Load(normalizedProfileId);
                wasActive = profile != null && string.Equals(
                    GetActiveProfileId(profile.AccountName, profile.CharacterName, profile.AccountId),
                    normalizedProfileId, StringComparison.OrdinalIgnoreCase);

                try
                {
                    var path = GetProfilePath(normalizedProfileId);
                    if (!string.IsNullOrWhiteSpace(path))
                        File.Delete(path);
                }
                catch (UnauthorizedAccessException ex)
                {
                    BlishWarnings.FileSaveBlocked(ex, profileId, "delete a SPARK profile");
                    Logger.Warn("Failed to delete a SPARK profile ({errorType}).", ex.GetType().Name);
                    throw new InvalidOperationException("Could not delete the profile file. Check file permissions and try again.");
                }
                catch (Exception ex)
                {
                    Logger.Warn("Failed to delete a SPARK profile ({errorType}).", ex.GetType().Name);
                    throw new InvalidOperationException("Could not delete the profile file. Check file permissions and try again.");
                }

                _profilesByIdCache.Remove(normalizedProfileId);
                _profilePathsById.Remove(normalizedProfileId);
                removed = UpdateActive(activeProfiles =>
                {
                    var keys = activeProfiles.Where(entry =>
                        string.Equals(entry.Value, normalizedProfileId, StringComparison.OrdinalIgnoreCase)
                        || (wasActive && IsSameCharacter(Load(entry.Value), profile.AccountName, profile.CharacterName, profile.AccountId)))
                        .Select(entry => entry.Key).ToList();

                    foreach (var key in keys)
                        activeProfiles.Remove(key);
                    return keys.Count > 0;
                });
            }

            if (wasActive && removed && profile != null)
                ActiveProfileChanged?.Invoke(profile.AccountName, profile.CharacterName, string.Empty);
        }


        public void Save(CharacterProfile profile)
        {
            if (profile == null)
                throw new InvalidOperationException("Cannot save a missing profile.");

            lock (_cacheLock)
            {
                if (string.IsNullOrWhiteSpace(profile.ProfileId))
                    profile.ProfileId = Guid.NewGuid().ToString();
                else
                    profile.ProfileId = profile.ProfileId.Trim();

                var existing = Load(profile.ProfileId);
                if (!string.IsNullOrWhiteSpace(existing?.AccountId))
                {
                    if (!AccountIdentity.Matches(existing.AccountId, existing.AccountName, profile.AccountId, profile.AccountName))
                        throw new InvalidOperationException("Cannot change a profile to a different account.");

                    if (string.IsNullOrWhiteSpace(profile.AccountId))
                        profile.AccountId = existing.AccountId;
                }

                if (!string.IsNullOrWhiteSpace(profile.AccountId))
                {
                    var accountId = AccountIdentity.NormalizeId(profile.AccountId);
                    if (accountId.Length == 0)
                        throw new InvalidOperationException("Account ID is invalid.");
                    profile.AccountId = accountId;
                }

                profile.ProfileName = ProfileName(profile);
                profile.DiscoveryTags = ProfileDiscoveryMapper.Normalize(profile.DiscoveryTags);
                if (profile.CreatedAt == default)
                    profile.CreatedAt = DateTime.UtcNow;
                profile.UpdatedAt = DateTime.UtcNow;

                var validation = _validator.Validate(profile);
                if (!validation.IsValid)
                    throw new InvalidOperationException(string.Join(Environment.NewLine, validation.Errors));

                var profilePath = GetProfilePath(profile.ProfileId);
                if (!FileStore.TryWrite(profilePath, profile, Logger, "SPARK profile"))
                    throw new InvalidOperationException("Could not save the profile file. Check file permissions and try again.");

                _profilesByIdCache[profile.ProfileId] = CloneProfile(profile);
                _profilePathsById[profile.ProfileId] = profilePath;
            }

            ProfileSaved?.Invoke(profile);
        }

        public void MigrateAccount(PlayerState state)
        {
            var accountId = AccountIdentity.NormalizeId(state?.AccountId);
            if (state == null || !state.IsCharacterApiVerified || accountId.Length == 0 || string.IsNullOrWhiteSpace(state.AccountName))
                return;

            var migrationKey = AccountIdentity.GetKey(accountId, state.AccountName) + "|" + NormalizeKey(state.AccountName);
            try
            {
                lock (_cacheLock)
                {
                    if (_migratedAccounts.Contains(migrationKey))
                        return;

                    var failed = false;
                    var accountProfiles = new List<CharacterProfile>();
                    foreach (var path in FileStore.GetFiles(_profilesDirectory, Logger, "SPARK profile"))
                    {
                        try
                        {
                            JObject json;
                            using (var reader = new JsonTextReader(new StringReader(File.ReadAllText(path))) { DateParseHandling = DateParseHandling.None })
                                json = JObject.Load(reader);

                            var profile = json.ToObject<CharacterProfile>();
                            if (profile == null || string.IsNullOrWhiteSpace(profile.ProfileId)
                                || !AccountIdentity.Matches(profile.AccountId, profile.AccountName, accountId, state.AccountName))
                                continue;

                            accountProfiles.Add(profile);
                            if (string.IsNullOrWhiteSpace(profile.AccountId))
                            {
                                var property = json.Property("AccountId", StringComparison.OrdinalIgnoreCase);
                                if (property == null)
                                    json["AccountId"] = accountId;
                                else
                                    property.Value = accountId;

                                if (!FileStore.TryWrite(path, json, Logger, "SPARK account migration"))
                                    throw new IOException("Could not write the migrated profile.");

                                _profilesByIdCache = null;
                            }
                        }
                        catch (Exception ex)
                        {
                            failed = true;
                            Logger.Warn("Could not link a local SPARK profile ({errorType}).", ex.GetType().Name);
                        }
                    }

                    UpdateActive(activeProfiles =>
                    {
                        var changed = false;
                        foreach (var profile in accountProfiles)
                        {
                            var key = GetActiveProfileKey(state.AccountName, profile.CharacterName, accountId);
                            if (activeProfiles.ContainsKey(key))
                                continue;

                            if (activeProfiles.TryGetValue(GetActiveProfileKey(profile.AccountName, profile.CharacterName), out var profileId)
                                || activeProfiles.TryGetValue(CharacterKey(profile.CharacterName), out profileId))
                            {
                                activeProfiles[key] = profileId;
                                changed = true;
                            }
                        }
                        return changed;
                    });

                    if (!failed)
                        _migratedAccounts.Add(migrationKey);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("Could not finish linking SPARK account data ({errorType}).", ex.GetType().Name);
            }
        }

        private CharacterProfile LoadFromFile(string path)
        {
            var profile = FileStore.ReadFile<CharacterProfile>(path, Logger, "SPARK profile");

            if (profile == null)
                return null;

            NormalizeProfile(profile);

            var validation = _validator.Validate(profile);

            if (validation.IsValid)
                return profile;

            Logger.Warn("Skipping invalid SPARK profile file: {errors}", string.Join("; ", validation.Errors));
            return null;
        }

        private string GetProfilePath(string profileId)
        {
            if (string.IsNullOrWhiteSpace(profileId))
                return null;

            lock (_cacheLock)
            {
                if (_profilePathsById.TryGetValue(profileId.Trim(), out var path))
                    return path;
            }

            return FileStore.GetSafePath(_profilesDirectory, profileId.Trim());
        }

        private Dictionary<string, CharacterProfile> GetProfileCacheLocked()
        {
            if (_profilesByIdCache == null)
                _profilesByIdCache = ReadProfiles();

            return _profilesByIdCache;
        }

        private Dictionary<string, CharacterProfile> ReadProfiles()
        {
            var cache = new Dictionary<string, CharacterProfile>(StringComparer.OrdinalIgnoreCase);
            _profilePathsById.Clear();

            foreach (var path in FileStore.GetFiles(_profilesDirectory, Logger, "SPARK profile"))
            {
                var profile = LoadFromFile(path);
                if (profile == null || string.IsNullOrWhiteSpace(profile.ProfileId))
                    continue;

                var profileId = profile.ProfileId.Trim();
                cache[profileId] = profile;
                _profilePathsById[profileId] = path;
            }

            return cache;
        }

        private Dictionary<string, string> LoadActiveProfiles()
        {
            lock (_cacheLock)
            {
                if (_activeProfilesCache == null)
                    _activeProfilesCache = ReadActiveProfiles();

                return new Dictionary<string, string>(_activeProfilesCache, StringComparer.OrdinalIgnoreCase);
            }
        }

        private Dictionary<string, string> ReadActiveProfiles()
        {
            var activeProfiles = FileStore.ReadFile<Dictionary<string, string>>(
                _activeProfilesPath,
                Logger,
                "SPARK active profile");

            if (activeProfiles == null)
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            return new Dictionary<string, string>(activeProfiles, StringComparer.OrdinalIgnoreCase);
        }

        // Moved to a helper so update/clear goes through instead of colliding with race conditions, seems much more stable now
        private bool UpdateActive(Func<Dictionary<string, string>, bool> update)
        {
            lock (_cacheLock)
            {
                if (_activeProfilesCache == null)
                    _activeProfilesCache = ReadActiveProfiles();

                var activeProfiles = new Dictionary<string, string>(_activeProfilesCache, StringComparer.OrdinalIgnoreCase);

                if (update == null || !update(activeProfiles))
                    return false;

                if (!FileStore.TryWrite(_activeProfilesPath, activeProfiles, Logger, "SPARK active profile"))
                    throw new InvalidOperationException("Could not save the active profile selection. Check file permissions and try again.");

                _activeProfilesCache = new Dictionary<string, string>(activeProfiles, StringComparer.OrdinalIgnoreCase);
                return true;
            }
        }

        private static void NormalizeProfile(CharacterProfile profile)
        {
            if (profile == null)
                return;

            profile.ProfileId = string.IsNullOrWhiteSpace(profile.ProfileId)
                ? Guid.NewGuid().ToString()
                : profile.ProfileId.Trim();

            profile.ProfileName = ProfileName(profile);

            profile.DiscoveryTags = ProfileDiscoveryMapper.Normalize(profile.DiscoveryTags);

            if (profile.CreatedAt == default)
            {
                profile.CreatedAt = profile.UpdatedAt == default
                    ? DateTime.UtcNow
                    : profile.UpdatedAt;
            }

            if (profile.UpdatedAt == default)
                profile.UpdatedAt = profile.CreatedAt;
        }

        // Match by account but use character-specific matching for local profiles if we don't know the account name at the time for some reason
        private static bool IsSameCharacter(CharacterProfile profile, string accountName, string officialCharacterName, string accountId = "")
        {
            if (profile == null || string.IsNullOrWhiteSpace(officialCharacterName)
                || !string.Equals(profile.CharacterName?.Trim(), officialCharacterName.Trim(), StringComparison.OrdinalIgnoreCase))
                return false;

            if (string.IsNullOrWhiteSpace(accountId) && string.IsNullOrWhiteSpace(accountName))
                return true;
            if (string.IsNullOrWhiteSpace(profile.AccountId) && string.IsNullOrWhiteSpace(profile.AccountName))
                return true;

            return AccountIdentity.Matches(profile.AccountId, profile.AccountName, accountId, accountName);
        }

        private static bool CanImport(CharacterProfile profile, string accountName, string currentCharacterName, string accountId = "")
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.ProfileId)
                || string.IsNullOrWhiteSpace(profile.CharacterName) || string.IsNullOrWhiteSpace(currentCharacterName))
                return false;

            return profile.IsCharacterVerified
                && !string.Equals(profile.CharacterName.Trim(), currentCharacterName.Trim(), StringComparison.OrdinalIgnoreCase)
                && AccountIdentity.Matches(profile.AccountId, profile.AccountName, accountId, accountName);
        }

        private static void ApplyImportTarget(CharacterProfile profile, PlayerState targetState)
        {
            profile.CharacterName = targetState.OfficialCharacterName.Trim();
            profile.AccountId = AccountIdentity.NormalizeId(targetState.AccountId);
            profile.AccountName = targetState.AccountName.Trim();
            profile.Race = targetState.Race?.Trim() ?? string.Empty;
            profile.Profession = targetState.Profession?.Trim() ?? string.Empty;
            profile.Specialization = targetState.Specialization?.Trim() ?? string.Empty;
            profile.IsCharacterVerified = targetState.IsCharacterApiVerified;
        }

        private static string ProfileName(CharacterProfile profile)
        {
            return string.IsNullOrWhiteSpace(profile?.ProfileName)
                ? "Default"
                : profile.ProfileName.Trim();
        }

        // Use a clone instead of the actual file so we don't mutate something unintentionally
        private static CharacterProfile CloneProfile(CharacterProfile profile)
        {
            return profile == null
                ? null
                : JsonConvert.DeserializeObject<CharacterProfile>(JsonConvert.SerializeObject(profile));
        }

        // Prevent duplicate profile names from imports, so it appends (2), (3), etc. at the end of them as needed.
        private string GetImportName(string sourceName, PlayerState targetState)
        {
            var baseName = LimitProfileName(sourceName);
            var candidate = baseName;
            var suffix = 2;

            var existingNames = ListForCharacter(targetState.AccountName, targetState.OfficialCharacterName, targetState.AccountId)
                .Select(ProfileName)
                .ToList();

            while (existingNames.Any(name => string.Equals(name, candidate, StringComparison.OrdinalIgnoreCase)))
            {
                var suffixText = $" ({suffix})";
                var maxBaseLength = Math.Max(1, ProfileLimits.MaxProfileNameLength - suffixText.Length);

                candidate = $"{LimitProfileName(baseName, maxBaseLength)}{suffixText}";
                suffix++;
            }

            return candidate;
        }

        private static string LimitProfileName(string value, int maxLength = ProfileLimits.MaxProfileNameLength)
        {
            var name = string.IsNullOrWhiteSpace(value) ? "Profile" : value.Trim();

            if (name.Length <= maxLength)
                return name;

            return name.Substring(0, maxLength).TrimEnd();
        }

        private static string GetActiveProfileKey(string accountName, string officialCharacterName, string accountId = "")
        {
            var accountKey = AccountIdentity.GetKey(accountId, accountName);
            if (accountKey.Length == 0)
                return CharacterKey(officialCharacterName);

            return accountKey + "|" + NormalizeKey(officialCharacterName);
        }

        private static string CharacterKey(string officialCharacterName)
        {
            return $"*|{NormalizeKey(officialCharacterName)}";
        }

        private static string NormalizeKey(string value)
        {
            return (value ?? string.Empty).Trim().ToLowerInvariant();
        }
    }
}
