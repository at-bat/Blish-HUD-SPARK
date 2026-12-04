using Blish_HUD;
using Blish_HUD.Controls;
using Microsoft.Xna.Framework;
using rp.spark.Models;
using rp.spark.Services;
using rp.spark.UI.Views;
using System;

namespace rp.spark.UI
{
    internal sealed class SparkWindows : IDisposable
    {
        private const int ProfileSelectionIcon = 156727;
        private const int EditProfileIcon = 156714;
        private const int ProfilePrefsIcon = 155052;
        private const int CurrentInfoIcon = 440023;
        private const int RecentlySeenIcon = 156680;
        private const int BookmarkIcon = 156722;
        private const int ChatSplitterIcon = 2338896;
        private const int ProfileDetailsIcon = 156720;

        private static readonly Point NearbyWindowSize = new Point(640, 350);
        private static readonly Point NearbyWindowDefaultLocation = new Point(40, 240);

        private readonly WindowBuilder _windowBuilder;
        private readonly ProfileRepository _profileRepository;
        private readonly ProfileCache _profileCache;
        private readonly ProfileNotes _notes;
        private readonly PlayerStateService _playerState;
        private readonly GlobalOocInfoStore _globalOocInfo;
        private readonly IconIndexService _iconIndexService;
        private readonly SparkSettings _settings;
        private readonly ProfileLoader _profileLoader;
        private readonly ProfileActions _profileActions;
        private readonly NearbyPresenceService _nearbyPresenceService;
        private readonly RollGroupService _rollGroups;
        private readonly Action _requestServerSync;
        private readonly Action<bool> _setNearbySharing;
        private TabbedWindow2 _settingsWindow;

        private ProfileEditorSession _profileEditorSession;
        private ChatSplitterSession _chatSplitterSession;
        private TabbedWindow2 _profileWindow;
        private TabbedWindow2 _savedProfilesWindow;
        private TabbedWindow2 _profileViewerWindow;
        private ProfileViewerView _profileViewerView;
        private ProfileDetailsViewerView _profileDetailsViewerView;
        private ProfileNotesView _profileNotesView;
        private StandardWindow _onlineListWindow;
        private SparkCompactWindow _nearbyWindow;
        private TabbedWindow2 _aboutWindow;
        private StandardWindow _blocklistWindow;
        private StandardWindow _rollGroupWindow;
        private TabbedWindow2 _chatSplitterWindow;
        private CharacterProfile _viewedProfile;
        private PlayerPresence _viewedPresence;

        public SparkWindows(
            WindowBuilder windowBuilder,
            ProfileRepository profileRepository,
            ProfileCache profileCache,
            ProfileNotes notes,
            PlayerStateService playerState,
            GlobalOocInfoStore globalOocInfo,
            IconIndexService iconIndexService,
            SparkSettings settings,
            ProfileLoader profileLoader,
            ProfileActions profileActions,
            NearbyPresenceService nearbyPresenceService,
            RollGroupService rollGroups,
            Action requestServerSync,
            Action<bool> setNearbySharing)
        {
            _windowBuilder = windowBuilder;
            _profileRepository = profileRepository;
            _profileCache = profileCache;
            _notes = notes;
            _playerState = playerState;
            _globalOocInfo = globalOocInfo;
            _iconIndexService = iconIndexService;
            _settings = settings;
            _profileLoader = profileLoader;
            _profileActions = profileActions;
            _nearbyPresenceService = nearbyPresenceService;
            _rollGroups = rollGroups;
            _requestServerSync = requestServerSync;
            _setNearbySharing = setNearbySharing;
        }

        public string ViewedProfileId { get; private set; }

        public string ViewedOfficialCharacterName { get; private set; }

        public bool IsProfileViewerVisible => _profileViewerWindow != null && _profileViewerWindow.Visible;
        private static readonly TimeSpan LoadingScreenTickDelay = TimeSpan.FromSeconds(1.5);

        private static readonly Logger Logger = Logger.GetLogger<SparkWindows>();
        private bool _isDisposed;

        internal static bool IsLoadingScreen()
        {
            return GameService.Gw2Mumble.IsAvailable
                && GameService.Gw2Mumble.TimeSinceTick >= LoadingScreenTickDelay;
        }

        internal bool ShouldHideGameplayWindows()
        {
            return !GameService.GameIntegration.Gw2Instance.IsInGame
                || IsLoadingScreen()
                || ShouldHideForGameUi();
        }

        private bool ShouldHideForGameUi()
        {
            return (_settings?.AutoHideGameUi.Value ?? true)
                && GameService.Gw2Mumble.UI.IsMapOpen;
        }

        private bool CanShowGameplayWindow()
        {
            return !ShouldHideGameplayWindows();
        }

        public void OpenProfileManager()
        {
            if (!CanShowGameplayWindow())
                return;

            var state = _playerState.GetCached();

            if (_profileWindow != null && _profileWindow.Visible)
            {
                _profileWindow.BringWindowToFront();
                return;
            }

            _profileEditorSession = new ProfileEditorSession(_profileRepository, _playerState, _globalOocInfo, state);
            CreateProfileWindow();
            _profileWindow.Show();
        }

        public void OpenMyProfile()
        {
            if (!CanShowGameplayWindow())
                return;

            ShowProfileViewer(_profileLoader.LoadMyProfile());
        }

        public void OpenOnlineList()
        {
            if (!CanShowGameplayWindow())
                return;

            if (_onlineListWindow == null)
                CreateOnlineListWindow();

            _onlineListWindow.Show(new OnlineProfilesView(
                cancellationToken => _profileLoader.LoadOnlineAsync(cancellationToken),
                _profileLoader.LoadCachedOnlineRows,
                OpenPresence,
                _profileActions.IsPresenceBookmarked,
                _profileActions.WatchSavedProfiles,
                _profileActions.UnwatchSavedProfiles,
                () => _settings.AutoRefreshOnlineProfiles.Value,
                value => _settings.AutoRefreshOnlineProfiles.Value = value,
                _settings));
        }

        public void OpenNearby()
        {
            if (!CanShowGameplayWindow())
                return;

            if (_nearbyWindow == null)
                CreateNearbyWindow();

            _nearbyWindow.Show(new NearbyView(
                _nearbyPresenceService,
                _settings,
                OpenPresence,
                locked => _nearbyWindow.DraggingLocked = locked));
        }

        public void OpenSavedProfiles()
        {
            if (!CanShowGameplayWindow())
                return;

            if (_savedProfilesWindow != null && _savedProfilesWindow.Visible)
            {
                _savedProfilesWindow.BringWindowToFront();
                return;
            }

            if (_savedProfilesWindow == null)
                CreateSavedWindow();

            _savedProfilesWindow.Show();
        }

        public void OpenAbout()
        {
            OpenAboutTab(0);
        }

        public void OpenRpResources()
        {
            OpenAboutTab(1);
        }

        private void OpenAboutTab(int tabIndex)
        {
            if (_aboutWindow == null)
                CreateAboutWindow(tabIndex);

            _aboutWindow.SelectedTab = _aboutWindow.Tabs.FromIndex(tabIndex);
            _aboutWindow.Show();
        }

        public void OpenBlocklist()
        {
            if (_blocklistWindow != null && _blocklistWindow.Visible)
            {
                _blocklistWindow.BringWindowToFront();
                return;
            }

            if (_blocklistWindow == null)
                CreateBlocklistWindow();

            _blocklistWindow.Show(new SparkBlocklistView(
                _settings,
                _profileActions.BlockAccount,
                _profileActions.UnblockAccount,
                _profileActions.WatchBlockedAccounts,
                _profileActions.UnwatchBlockedAccounts));
        }

        public void OpenRollGroup()
        {
            if (!CanShowGameplayWindow())
                return;

            if (_rollGroupWindow != null && _rollGroupWindow.Visible)
            {
                _rollGroupWindow.BringWindowToFront();
                return;
            }

            if (_rollGroupWindow == null)
                CreateRollGroupWindow();

            _rollGroupWindow.Show(new RollGroupView(_rollGroups));
        }

        public void OpenChatSplitter()
        {
            if (!CanShowGameplayWindow())
                return;

            if (_chatSplitterWindow != null
                && _chatSplitterWindow.Visible)
            {
                _chatSplitterWindow.BringWindowToFront();
                return;
            }

            _chatSplitterSession =
                new ChatSplitterSession();

            CreateChatSplitterWindow();
            _chatSplitterWindow.Show();
        }

        public void OpenSettings()
        {
            if (_settingsWindow != null && _settingsWindow.Visible)
            {
                _settingsWindow.BringWindowToFront();
                return;
            }

            if (_settingsWindow == null)
                CreateSettingsWindow();

            _settingsWindow.Show();
        }

        public void ShowProfileViewer(ProfileViewData viewData)
        {
            if (viewData == null)
                return;

            ShowProfileViewer(viewData.Profile, viewData.Presence);
        }

        public void ShowProfileViewer(CharacterProfile profile, PlayerPresence presence)
        {
            if (!CanShowGameplayWindow())
                return;

            if (profile == null)
                profile = new CharacterProfile();

            if (presence == null)
                presence = new PlayerPresence();

            if (_profileViewerWindow == null)
                CreateViewerWindow();

            _viewedProfile = profile;
            _viewedPresence = presence;
            ViewedProfileId = profile.ProfileId;
            ViewedOfficialCharacterName = profile.CharacterName;

            _profileActions.SaveToRecent(profile, presence);

            _profileViewerView?.SetProfile(profile, presence);
            _profileDetailsViewerView?.SetProfile(profile);
            _profileNotesView?.SetProfile(profile, presence);
            _profileViewerWindow.Show();
        }

        public bool IsViewingProfile(CharacterProfile profile)
        {
            if (profile == null)
                return false;

            return !string.IsNullOrWhiteSpace(ViewedProfileId)
                && string.Equals(ViewedProfileId, profile.ProfileId, StringComparison.OrdinalIgnoreCase);
        }

        public bool IsViewingCharacter(string officialCharacterName)
        {
            return !string.IsNullOrWhiteSpace(ViewedOfficialCharacterName)
                && string.Equals(
                    ViewedOfficialCharacterName.Trim(),
                    officialCharacterName?.Trim(),
                    StringComparison.OrdinalIgnoreCase);
        }

        private void CreateProfileWindow()
        {
            _windowBuilder.DisposeWindow(_profileWindow);
            _profileWindow = _windowBuilder.MakeTabbedWindow("Profile Editor", "rp.spark.profile-window");

            _profileWindow.Tabs.Add(new Tab(
                _windowBuilder.IconFromAsset(ProfileSelectionIcon),
                () => new ProfileManagementView(_profileEditorSession),
                "Profile Selection",
                100));

            _profileWindow.Tabs.Add(new Tab(
                _windowBuilder.IconFromAsset(EditProfileIcon),
                () => new ProfileEditorView(_profileEditorSession, _iconIndexService),
                "Edit Profile",
                110));

            _profileWindow.Tabs.Add(new Tab(
                _windowBuilder.IconFromAsset(ProfileDetailsIcon),
                () => new ProfileDetailsEditorView(_profileEditorSession),
                "Details",
                115));

            _profileWindow.Tabs.Add(new Tab(
                _windowBuilder.IconFromAsset(ProfilePrefsIcon),
                () => new ProfileEditorPreferencesView(_profileEditorSession),
                "Preferences",
                120));

            _profileWindow.Tabs.Add(new Tab(
                _windowBuilder.IconFromAsset(CurrentInfoIcon),
                () => new ProfileEditorCurrentInfoView(_profileEditorSession),
                "Current Info",
                130));
        }

        private void CreateViewerWindow()
        {
            _profileViewerWindow = _windowBuilder.MakeTabbedWindow("Profile Viewer", "rp.spark.profile-viewer-window");

            _profileViewerWindow.Tabs.Add(new Tab(
                _windowBuilder.IconFromAsset(EditProfileIcon),
                () =>
                {
                    _profileViewerView = new ProfileViewerView(
                        _viewedProfile,
                        _viewedPresence,
                        _profileActions.ToggleProfileBookmark,
                        _profileActions.IsProfileBookmarked,
                        _profileActions.ToggleProfileBlock,
                        _profileActions.IsProfileBlocked,
                        _profileActions.ReportProfile);

                    return _profileViewerView;
                },
                "View Profile",
                100));

            _profileViewerWindow.Tabs.Add(new Tab(
                _windowBuilder.IconFromAsset(ProfileDetailsIcon),
                () =>
                {
                    _profileDetailsViewerView = new ProfileDetailsViewerView(_viewedProfile);
                    return _profileDetailsViewerView;
                },
                "Details",
                110));

            _profileViewerWindow.Tabs.Add(new Tab(
                _windowBuilder.IconFromAsset(ProfileSelectionIcon),
                () =>
                {
                    _profileNotesView = new ProfileNotesView(
                        _notes,
                        _viewedProfile,
                        _viewedPresence);

                    return _profileNotesView;
                },
                "Notes",
                120));
        }

        private void CreateOnlineListWindow()
        {
            _onlineListWindow = _windowBuilder.MakeWindow(
                "Online Profiles",
                "rp.spark.online-list-window",
                new Rectangle(96, 22, WindowBuilder.TabbedWindowContentWidth, 654));
        }

        private void CreateChatSplitterWindow()
        {
            _windowBuilder.DisposeWindow(_chatSplitterWindow);

            _chatSplitterWindow =
                _windowBuilder.MakeTabbedWindow(
                    "Chat Splitter",
                    "rp.spark.chat-splitter-window");

            var session = _chatSplitterSession
                ?? (_chatSplitterSession =
                    new ChatSplitterSession());

            _chatSplitterWindow.Tabs.Add(new Tab(
                _windowBuilder.IconFromAsset(
                    ChatSplitterIcon),
                () => new ChatSplitterView(
                    session,
                    _settings.ChatSplitter),
                "Splitter",
                100));

            _chatSplitterWindow.Tabs.Add(new Tab(
                _windowBuilder.IconFromAsset(
                    ProfilePrefsIcon),
                () => new ChatSplitterSettingsView(
                    _settings.ChatSplitter),
                "Settings",
                110));
        }

        private void CreateNearbyWindow()
        {
            _nearbyWindow = _windowBuilder.MakeCompactWindow(
                "Nearby Players",
                NearbyWindowSize);

            _nearbyWindow.Location = ClampToScreen(
                _settings.GetNearbyWindowLocation(NearbyWindowDefaultLocation),
                NearbyWindowSize);

            _nearbyWindow.LocationSaved += location =>
            {
                _settings.SetNearbyWindowLocation(ClampToScreen(location, NearbyWindowSize));
            };

            _nearbyWindow.DraggingLocked = _settings.NearbyWindowLock.Value;
        }

        private static Point ClampToScreen(Point location, Point size)
        {
            var screenSize = GameService.Graphics.SpriteScreen.Size;

            var maxX = Math.Max(0, screenSize.X - size.X);
            var maxY = Math.Max(0, screenSize.Y - size.Y);

            return new Point(
                Clamp(location.X, 0, maxX),
                Clamp(location.Y, 0, maxY));
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min)
                return min;

            return value > max ? max : value;
        }

        private void CreateSavedWindow()
        {
            _savedProfilesWindow = _windowBuilder.MakeTabbedWindow("Saved Profiles", "rp.spark.saved-profiles-window");

            _savedProfilesWindow.Tabs.Add(new Tab(
                _windowBuilder.IconFromAsset(RecentlySeenIcon),
                () => new SavedProfilesView(
                    _profileCache.ListRecent,
                    OpenSavedProfile,
                    SavedProfilesMode.Recent,
                    _settings,
                    _settings.IsBlockedAccount,
                    null,
                    _profileActions.WatchSavedProfiles,
                    _profileActions.UnwatchSavedProfiles,
                    () => _settings.ShowMatureProfiles.Value),
                "Recent",
                100));

            _savedProfilesWindow.Tabs.Add(new Tab(
                _windowBuilder.IconFromAsset(BookmarkIcon),
                () => new SavedProfilesView(
                    _profileCache.ListBookmarked,
                    OpenSavedProfile,
                    SavedProfilesMode.Bookmarks,
                    _settings,
                    _settings.IsBlockedAccount,
                    _profileActions.RemoveBookmark,
                    _profileActions.WatchSavedProfiles,
                    _profileActions.UnwatchSavedProfiles,
                    () => _settings.ShowMatureProfiles.Value),
                "Bookmarks",
                110));
        }

        private async void OpenPresence(PlayerPresence presence)
        {
            try
            {
                var viewData = await _profileLoader.LoadOnlineProfileAsync(presence);

                if (_isDisposed)
                    return;

                SparkUiThread.Queue(() =>
                {
                    if (!_isDisposed)
                        ShowProfileViewer(viewData);
                });
            }
            catch (OperationCanceledException)
            {
                // Window or module closed while profile was loading probably
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Failed to open SPARK profile");
            }
        }

        // Fixing this so we removed saved entries if we cannot load them
        private async void OpenSavedProfile(SavedProfileSummary summary, Action<string> showStatus)
        {
            if (summary == null)
                return;

            if (summary.IsMature && !_settings.ShowMatureProfiles.Value)
                return;

            try
            {
                var record = _profileCache.Load(summary.CacheKey);

                if (record == null)
                {
                    _profileActions.RemoveSavedProfile(summary);

                    var profileName = ProfileText.SavedCharacterName(summary);
                    showStatus?.Invoke($"Warning: {profileName} not found. Entry removed from list.");

                    return;
                }

                var viewData = await _profileLoader.LoadSavedProfileAsync(record);

                if (viewData == null)
                    return;

                SparkUiThread.Queue(() =>
                {
                    if (!_isDisposed)
                        ShowProfileViewer(viewData);
                });
            }
            catch (OperationCanceledException)
            {
                // Window/module closed while profile was loading probably
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Failed to open saved SPARK profile");
                showStatus?.Invoke("Couldn't open this saved profile.");
            }
        }

        private void CreateAboutWindow(int tabIndex)
        {
            _aboutWindow = _windowBuilder.MakeTabbedWindow("About & RP Resources", "rp.spark.about-window");

            var aboutTab = new Tab(_windowBuilder.IconFromAsset(CurrentInfoIcon), () => new SparkAboutView(), "About SPARK", 100);
            var resourcesTab = new Tab(_windowBuilder.IconFromAsset(BookmarkIcon), () => new SparkResourcesView(), "RP Resources", 110);

            if (tabIndex == 1)
            {
                _aboutWindow.Tabs.Add(resourcesTab);
                _aboutWindow.Tabs.Add(aboutTab);
            }
            else
            {
                _aboutWindow.Tabs.Add(aboutTab);
                _aboutWindow.Tabs.Add(resourcesTab);
            }
        }

        private void CreateBlocklistWindow()
        {
            _blocklistWindow = _windowBuilder.MakeWindow(
                "Blocked Accounts",
                "rp.spark.blocklist-window",
                new Rectangle(70, 60, 760, 610));
        }

        private void CreateRollGroupWindow()
        {
            _rollGroupWindow = _windowBuilder.MakeWindow(
                "Roll Group",
                "rp.spark.roll-group-window",
                new Rectangle(70, 60, 760, 610));

            _rollGroupWindow.Shown += HandleRollGroupWindowShown;
            _rollGroupWindow.Hidden += HandleRollGroupWindowHidden;
        }

        private void HandleRollGroupWindowShown(object sender, EventArgs e)
        {
            _rollGroups.SetPollingEnabled(true);
        }

        private void HandleRollGroupWindowHidden(object sender, EventArgs e)
        {
            _rollGroups.SetPollingEnabled(false);
        }

        private void CreateSettingsWindow()
        {
            _settingsWindow = _windowBuilder.MakeTabbedWindow("Settings", "rp.spark.settings-window");

            _settingsWindow.Tabs.Add(new Tab(
                _windowBuilder.IconFromAsset(ProfilePrefsIcon),
                () => new SparkOptionsView(
                    _settings,
                    _requestServerSync,
                    _setNearbySharing,
                    HandleMaturePreferenceChanged),
                "General",
                100));
        }

        public void HandleMaturePreferenceChanged(bool enabled)
        {
            if (enabled)
                return;

            _windowBuilder.DisposeWindow(_onlineListWindow);
            _onlineListWindow = null;

            _windowBuilder.DisposeWindow(_savedProfilesWindow);
            _savedProfilesWindow = null;

            var viewingMatureProfile =
                _viewedProfile?.IsMature == true
                || _viewedPresence?.IsMature == true;

            if (!viewingMatureProfile)
                return;

            var currentAccountName =
                _playerState?.GetCached()?.AccountName ?? string.Empty;

            var viewedAccountName = TextUtil.FirstNonEmpty(
                _viewedPresence?.AccountName,
                _viewedProfile?.AccountName);

            var viewingOwnProfile =
                !string.IsNullOrWhiteSpace(currentAccountName)
                && string.Equals(
                    currentAccountName.Trim(),
                    viewedAccountName?.Trim(),
                    StringComparison.OrdinalIgnoreCase);

            if (viewingOwnProfile)
                return;

            _windowBuilder.DisposeWindow(_profileViewerWindow);
            _profileViewerWindow = null;
            _profileViewerView = null;
            _profileDetailsViewerView = null;
            _profileNotesView = null;
            _viewedProfile = null;
            _viewedPresence = null;
            ViewedProfileId = null;
            ViewedOfficialCharacterName = null;
        }

        public void CloseGameplayWindows()
        {
            _windowBuilder.DisposeWindow(_profileWindow);
            _profileWindow = null;
            _profileEditorSession = null;

            _windowBuilder.DisposeWindow(_savedProfilesWindow);
            _savedProfilesWindow = null;

            _windowBuilder.DisposeWindow(_profileViewerWindow);
            _profileViewerWindow = null;
            _profileViewerView = null;
            _profileDetailsViewerView = null;
            _profileNotesView = null;

            _windowBuilder.DisposeWindow(_onlineListWindow);
            _onlineListWindow = null;

            _windowBuilder.DisposeWindow(_chatSplitterWindow);
            _chatSplitterWindow = null;
            _chatSplitterSession = null;

            _rollGroups.SetPollingEnabled(false);
            _windowBuilder.DisposeWindow(_rollGroupWindow);
            _rollGroupWindow = null;

            _nearbyWindow?.Dispose();
            _nearbyWindow = null;

            _viewedProfile = null;
            _viewedPresence = null;
            ViewedProfileId = null;
            ViewedOfficialCharacterName = null;
        }

        public void Dispose()
        {
            _isDisposed = true;

            CloseGameplayWindows();

            _windowBuilder.DisposeWindow(_aboutWindow);
            _aboutWindow = null;

            // Keeping this out of the gameplay windows (for auto hide) as it's more of a setting view and more important
            _windowBuilder.DisposeWindow(_blocklistWindow);
            _blocklistWindow = null;

            _windowBuilder.DisposeWindow(_settingsWindow);
            _settingsWindow = null;

            _windowBuilder.Clear();
        }
    }
}
