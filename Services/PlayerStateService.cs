using Blish_HUD;
using Blish_HUD.Modules.Managers;
using Gw2Sharp.WebApi.V2.Models;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace rp.spark.Services
{
    public class PlayerStateService
    {
        private static readonly Logger Logger = Logger.GetLogger<PlayerStateService>();
        private const string HiddenLocationName = "Hidden";
        private static readonly TimeSpan AccountRefreshInterval = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan CharacterRefreshInterval = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan AccountFailureRetryInterval = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan CharacterFailureRetryInterval = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan MapResolveRetryInterval = TimeSpan.FromSeconds(15);

        private readonly Gw2ApiManager _gw2ApiManager;
        private readonly SparkSettings _settings;
        private readonly Dictionary<int, string> _mapNameCache = new Dictionary<int, string>();
        private readonly Dictionary<int, DateTime> _mapRetryAfter = new Dictionary<int, DateTime>();
        private readonly Dictionary<string, CharacterApiSnapshot> _characterCache = new Dictionary<string, CharacterApiSnapshot>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> _characterRetryAfter = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly object _lastStateLock = new object();
        private readonly object _accountCacheLock = new object();
        private PlayerState _lastState = new PlayerState();
        private string _cachedAccountId = string.Empty;
        private string _cachedAccountName = string.Empty;
        private DateTime _accountFetchedAt = DateTime.MinValue;
        private DateTime _nextAccountLookup = DateTime.MinValue;
        private int _accountCacheVersion;
        public event Action<PlayerState> StateUpdated;

        public PlayerStateService(Gw2ApiManager gw2ApiManager, SparkSettings settings)
        {
            _gw2ApiManager = gw2ApiManager;
            _settings = settings;
        }

        public async Task<PlayerState> GetCurrentAsync(CancellationToken cancellationToken = default)
        {
            var cacheVersion = GetAccountCacheVersion();
            var state = ReadMumble();

            await LoadAccountAsync(state, cacheVersion, cancellationToken);
            await TryVerifyCharacterAsync(state, cacheVersion, cancellationToken);

            if (IsLocationHidden())
            {
                state.MapId = 0;
                state.LocationName = HiddenLocationName;
                state.IsLocationResolved = true;
            }
            else
            {
                var location = await GetLocationNameAsync(state.MapId, cancellationToken);
                state.LocationName = location.Name;
                state.IsLocationResolved = location.IsResolved;
            }

            if (!SetLastState(state, cacheVersion))
                return GetCached();

            StateUpdated?.Invoke(CloneState(state));
            return state;
        }

        // Pull fresh game info as it is now so we can keep the UI responsive
        // Background will catch up after, this just feels better UX-wise and feels less slow/clunky
        public PlayerState GetCached()
        {
            var state = ReadMumble();
            var lastState = GetLastState();
            var sameCharacter = !string.IsNullOrWhiteSpace(state.OfficialCharacterName)
                             && string.Equals(
                                 state.OfficialCharacterName,
                                 lastState?.OfficialCharacterName,
                                 StringComparison.OrdinalIgnoreCase);

            if (lastState != null)
            {
                state.AccountId = lastState.AccountId;
                state.AccountName = lastState.AccountName;
                state.HasCharactersPermission = lastState.HasCharactersPermission;
                state.IsCharacterApiVerified = sameCharacter && lastState.IsCharacterApiVerified;

                if (sameCharacter)
                {
                    if (string.IsNullOrWhiteSpace(state.Race))
                        state.Race = lastState.Race;

                    if (string.IsNullOrWhiteSpace(state.Profession))
                        state.Profession = lastState.Profession;

                    if (string.IsNullOrWhiteSpace(state.Specialization))
                        state.Specialization = lastState.Specialization;
                }

                if (state.MapId > 0 && state.MapId == lastState.MapId)
                {
                    state.LocationName = lastState.LocationName;
                    state.IsLocationResolved = lastState.IsLocationResolved;
                }
            }

            if (IsLocationHidden())
            {
                state.MapId = 0;
                state.LocationName = HiddenLocationName;
                state.IsLocationResolved = true;
                return state;
            }

            if (string.IsNullOrWhiteSpace(state.LocationName))
            {
                state.LocationName = GetLocationFallback(state.MapId);
                state.IsLocationResolved = state.MapId <= 0;
            }

            return state;
        }

        private PlayerState GetLastState()
        {
            lock (_lastStateLock)
            {
                return CloneState(_lastState);
            }
        }

        private bool SetLastState(PlayerState state, int cacheVersion)
        {
            lock (_accountCacheLock)
            {
                if (cacheVersion != _accountCacheVersion)
                    return false;

                lock (_lastStateLock)
                {
                    _lastState = CloneState(state) ?? new PlayerState();
                }

                return true;
            }
        }

        private int GetAccountCacheVersion()
        {
            lock (_accountCacheLock)
            {
                return _accountCacheVersion;
            }
        }

        public void ClearAccountCache()
        {
            lock (_accountCacheLock)
            {
                _accountCacheVersion++;
                _cachedAccountId = string.Empty;
                _cachedAccountName = string.Empty;
                _accountFetchedAt = DateTime.MinValue;
                _nextAccountLookup = DateTime.MinValue;

                lock (_characterCache)
                    _characterCache.Clear();
                lock (_characterRetryAfter)
                    _characterRetryAfter.Clear();
                lock (_lastStateLock)
                {
                    _lastState.AccountId = string.Empty;
                    _lastState.AccountName = string.Empty;
                    _lastState.IsCharacterApiVerified = false;
                    _lastState.HasCharactersPermission = false;
                }
            }
        }

        private bool TryGetCachedAccount(out string accountId, out string accountName)
        {
            lock (_accountCacheLock)
            {
                if (IsFresh(_accountFetchedAt, AccountRefreshInterval)
                    || DateTime.UtcNow < _nextAccountLookup)
                {
                    accountId = _cachedAccountId;
                    accountName = _cachedAccountName;
                    return true;
                }
            }

            accountId = string.Empty;
            accountName = string.Empty;
            return false;
        }

        private bool CacheAccount(string accountId, string accountName, int cacheVersion)
        {
            lock (_accountCacheLock)
            {
                if (cacheVersion != _accountCacheVersion)
                    return false;

                _cachedAccountId = accountId;
                _cachedAccountName = accountName;
                _accountFetchedAt = DateTime.UtcNow;
                _nextAccountLookup = DateTime.MinValue;
                return true;
            }
        }

        private void SetAccountRetry(int cacheVersion)
        {
            lock (_accountCacheLock)
            {
                if (cacheVersion == _accountCacheVersion)
                    _nextAccountLookup = DateTime.UtcNow + AccountFailureRetryInterval;
            }
        }

        private PlayerState ReadMumble()
        {
            var state = new PlayerState
            {
                IsMumbleAvailable = GameService.Gw2Mumble.IsAvailable,
                IsInGame = GameService.GameIntegration.Gw2Instance.IsInGame
            };

            if (!state.IsMumbleAvailable || !state.IsInGame)
                return state;

            state.OfficialCharacterName = GameService.Gw2Mumble.PlayerCharacter.Name?.Trim() ?? string.Empty;
            state.Race = FormatGameValue(GameService.Gw2Mumble.PlayerCharacter.Race);
            state.Profession = FormatGameValue(GameService.Gw2Mumble.PlayerCharacter.Profession);
            state.Specialization = FormatGameValue(GameService.Gw2Mumble.PlayerCharacter.Specialization);
            if (IsLocationHidden())
            {
                state.LocationName = HiddenLocationName;
                state.IsLocationResolved = true;
            }
            else
            {
                state.MapId = GameService.Gw2Mumble.CurrentMap.Id;
                state.IsLocationResolved = state.MapId <= 0;
            }

            return state;
        }

        private async Task LoadAccountAsync(PlayerState state, int cacheVersion, CancellationToken cancellationToken)
        {
            try
            {
                if (!HasApiPermissions(TokenPermission.Account))
                    return;

                if (TryGetCachedAccount(out var cachedId, out var cachedName))
                {
                    state.AccountId = cachedId;
                    state.AccountName = cachedName;
                    return;
                }

                var account = await _gw2ApiManager.Gw2ApiClient.V2.Account.GetAsync(cancellationToken) ?? throw new InvalidOperationException("The GW2 API returned no account information.");
                var accountId = AccountIdentity.NormalizeId(Convert.ToString(account.Id));
                var accountName = account.Name?.Trim() ?? string.Empty;
                if (accountId.Length == 0 || accountName.Length == 0)
                    throw new InvalidOperationException("The GW2 API returned incomplete account information.");

                if (!CacheAccount(accountId, accountName, cacheVersion))
                    return;

                state.AccountId = accountId;
                state.AccountName = accountName;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                SetAccountRetry(cacheVersion);
                BlishWarnings.HttpBlocked(ex, "load your GW2 account information");
                Logger.Warn(ex, "Failed to load account information from the GW2 API.");
            }
        }

        // Fix for new presence cache so location doesn't cache bad map names (Map 139 instead of Rata Sum, etc.)
        // Secondary fix by marking it unresolved so presence waits for it before publishing
        private async Task<LocationNameResult> GetLocationNameAsync(int mapId, CancellationToken cancellationToken)
        {
            if (mapId <= 0)
                return LocationNameResult.Resolved(GetLocationFallback(mapId));

            lock (_mapNameCache)
            {
                if (_mapNameCache.TryGetValue(mapId, out var cachedName))
                    return LocationNameResult.Resolved(cachedName);
            }

            try
            {
                if (IsMapRetryCoolingDown(mapId))
                    return LocationNameResult.Unresolved(GetLocationFallback(mapId));

                var map = await GameService.Gw2WebApi.AnonymousConnection.Client.V2.Maps.GetAsync(mapId, cancellationToken);
                var mapName = map?.Name?.Trim() ?? string.Empty;

                if (string.IsNullOrWhiteSpace(mapName))
                {
                    SetMapRetry(mapId);
                    return LocationNameResult.Unresolved(GetLocationFallback(mapId));
                }

                lock (_mapNameCache)
                {
                    _mapNameCache[mapId] = mapName;
                }

                ClearMapRetry(mapId);
                return LocationNameResult.Resolved(mapName);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                SetMapRetry(mapId);
                BlishWarnings.HttpBlocked(ex, "resolve your current GW2 map");
                Logger.Warn(
                    "Failed to resolve the current GW2 map ({errorType}).",
                    ex.GetType().Name);
                return LocationNameResult.Unresolved(GetLocationFallback(mapId));
            }
        }

        private static string GetLocationFallback(int mapId)
        {
            return mapId > 0
                ? $"Map {mapId}"
                : "Unknown";
        }

        // Character MUST be owned by the account and match
        private async Task TryVerifyCharacterAsync(PlayerState state, int cacheVersion, CancellationToken cancellationToken)
        {
            state.HasCharactersPermission = HasApiPermissions(TokenPermission.Account, TokenPermission.Characters);

            if (!state.CanEditProfile || !state.HasCharactersPermission)
                return;

            try
            {
                if (TryApplyCachedCharacter(state))
                    return;

                if (IsCharacterRetryCoolingDown(state.OfficialCharacterName))
                    return;

                var character = await _gw2ApiManager.Gw2ApiClient.V2.Characters.GetAsync(
                    state.OfficialCharacterName,
                    cancellationToken);

                if (character == null)
                    return;

                lock (_accountCacheLock)
                {
                    if (cacheVersion != _accountCacheVersion)
                        return;

                    state.IsCharacterApiVerified = true;

                    if (!string.IsNullOrWhiteSpace(character.Race))
                        state.Race = character.Race.Trim();

                    if (!string.IsNullOrWhiteSpace(character.Profession))
                        state.Profession = character.Profession.Trim();

                    CacheCharacter(state);
                    ClearCharacterRetry(state.OfficialCharacterName);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                lock (_accountCacheLock)
                {
                    if (cacheVersion != _accountCacheVersion)
                        return;

                    SetCharacterRetry(state.OfficialCharacterName);
                }

                BlishWarnings.HttpBlocked(ex, "verify your GW2 character");
                Logger.Warn("Failed to verify the current GW2 character with the GW2 API ({errorType}).", ex.GetType().Name);
                state.IsCharacterApiVerified = false;
            }
        }

        private bool TryApplyCachedCharacter(PlayerState state)
        {
            if (state == null || string.IsNullOrWhiteSpace(state.OfficialCharacterName))
                return false;

            lock (_characterCache)
            {
                if (!_characterCache.TryGetValue(state.OfficialCharacterName.Trim(), out var cached)
                    || !IsFresh(cached.FetchedAt, CharacterRefreshInterval))
                    return false;

                state.IsCharacterApiVerified = cached.IsVerified;

                if (!string.IsNullOrWhiteSpace(cached.Race))
                    state.Race = cached.Race;

                if (!string.IsNullOrWhiteSpace(cached.Profession))
                    state.Profession = cached.Profession;

                return true;
            }
        }

        private void CacheCharacter(PlayerState state)
        {
            if (state == null || string.IsNullOrWhiteSpace(state.OfficialCharacterName))
                return;

            lock (_characterCache)
            {
                _characterCache[state.OfficialCharacterName.Trim()] = new CharacterApiSnapshot
                {
                    Race = state.Race?.Trim() ?? string.Empty,
                    Profession = state.Profession?.Trim() ?? string.Empty,
                    IsVerified = state.IsCharacterApiVerified,
                    FetchedAt = DateTime.UtcNow
                };
            }
        }

        private bool IsCharacterRetryCoolingDown(string characterName)
        {
            if (string.IsNullOrWhiteSpace(characterName))
                return false;

            lock (_characterRetryAfter)
            {
                return _characterRetryAfter.TryGetValue(characterName.Trim(), out var retryAfter)
                    && DateTime.UtcNow < retryAfter;
            }
        }

        private void SetCharacterRetry(string characterName)
        {
            if (string.IsNullOrWhiteSpace(characterName))
                return;

            lock (_characterRetryAfter)
            {
                _characterRetryAfter[characterName.Trim()] = DateTime.UtcNow + CharacterFailureRetryInterval;
            }
        }

        private void ClearCharacterRetry(string characterName)
        {
            if (string.IsNullOrWhiteSpace(characterName))
                return;

            lock (_characterRetryAfter)
            {
                _characterRetryAfter.Remove(characterName.Trim());
            }
        }

        private bool IsMapRetryCoolingDown(int mapId)
        {
            lock (_mapRetryAfter)
            {
                return _mapRetryAfter.TryGetValue(mapId, out var retryAfter)
                    && DateTime.UtcNow < retryAfter;
            }
        }

        private void SetMapRetry(int mapId)
        {
            lock (_mapRetryAfter)
            {
                _mapRetryAfter[mapId] = DateTime.UtcNow + MapResolveRetryInterval;
            }
        }

        private void ClearMapRetry(int mapId)
        {
            lock (_mapRetryAfter)
            {
                _mapRetryAfter.Remove(mapId);
            }
        }

        private bool HasApiPermissions(params TokenPermission[] permissions)
        {
            return _gw2ApiManager != null
                && _gw2ApiManager.HasSubtoken
                && _gw2ApiManager.HasPermissions(permissions);
        }

        private bool IsLocationHidden()
        {
            return _settings?.HideLocation?.Value ?? false;
        }

        private static string FormatGameValue(object value)
        {
            var text = value?.ToString() ?? string.Empty;

            return string.Equals(text, "None", StringComparison.OrdinalIgnoreCase)
                || string.Equals(text, "Unknown", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : text;
        }

        private static PlayerState CloneState(PlayerState state)
        {
            if (state == null)
                return null;

            return new PlayerState
            {
                IsMumbleAvailable = state.IsMumbleAvailable,
                IsInGame = state.IsInGame,
                OfficialCharacterName = state.OfficialCharacterName,
                Race = state.Race,
                Profession = state.Profession,
                Specialization = state.Specialization,
                MapId = state.MapId,
                LocationName = state.LocationName,
                IsLocationResolved = state.IsLocationResolved,
                AccountId = state.AccountId,
                AccountName = state.AccountName,
                IsCharacterApiVerified = state.IsCharacterApiVerified,
                HasCharactersPermission = state.HasCharactersPermission
            };
        }

        private static bool IsFresh(DateTime fetchedAt, TimeSpan interval)
        {
            return fetchedAt != default && DateTime.UtcNow - fetchedAt < interval;
        }

        private class LocationNameResult
        {
            public string Name { get; set; } = string.Empty;

            public bool IsResolved { get; set; }

            public static LocationNameResult Resolved(string name)
            {
                return new LocationNameResult
                {
                    Name = name ?? string.Empty,
                    IsResolved = true
                };
            }

            public static LocationNameResult Unresolved(string name)
            {
                return new LocationNameResult
                {
                    Name = name ?? string.Empty,
                    IsResolved = false
                };
            }
        }

        private class CharacterApiSnapshot
        {
            public string Race { get; set; } = string.Empty;

            public string Profession { get; set; } = string.Empty;

            public bool IsVerified { get; set; }

            public DateTime FetchedAt { get; set; }
        }
    }
}
