using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using PRoCon.Core;
using PRoCon.Core.Logging;
using PRoCon.Core.Players;
using PRoCon.Core.Remote;
using PRoCon.UI.Models;
using PRoCon.UI.Services;

namespace PRoCon.UI.Views
{
    public partial class MainWindow : Window
    {
        private PRoConApplication _application;
        private ServerEntry _selectedServer;
        private int _activeTab = 6; // Default to Info tab
        private readonly ObservableCollection<ServerEntry> _servers = new ObservableCollection<ServerEntry>();
        private readonly Dictionary<string, ServerEntry> _serverLookup = new Dictionary<string, ServerEntry>(StringComparer.OrdinalIgnoreCase);

        // Adaptive polling: 1-second master tick, per-server schedule (5s–30s)
        private DispatcherTimer _playerListTimer;
        private readonly Dictionary<string, ConnectionHealthTracker> _healthTrackers = new Dictionary<string, ConnectionHealthTracker>(StringComparer.OrdinalIgnoreCase);

        // Console command history & autocomplete
        private readonly List<string> _commandHistory = new List<string>();
        private int _historyIndex = -1;

        private bool IsCommandForCurrentGame(RconCommandDef cmd)
        {
            // If server reported supported commands via admin.help, use that
            if (_selectedServer?.SupportedCommands.Count > 0)
                return _selectedServer.SupportedCommands.Contains(cmd.Name);

            // Fall back to static game-type filtering
            if (cmd.Games == null) return true;
            string gameType = _selectedServer?.GameType;
            if (string.IsNullOrEmpty(gameType)) return true;
            return cmd.Games.Contains(gameType);
        }

        // Panel instances
        private MapListPanel _mapListPanel;
        private BanListPanel _banListPanel;
        private ReservedSlotsPanel _reservedSlotsPanel;
        private PluginsPanel _pluginsPanel;
        private AccountsPanel _accountsPanel;
        private EventsPanel _eventsPanel;
        private ServerSettingsPanel _serverSettingsPanel;
        private PlayerActionsPanel _playerActionsPanel;
        private LayerPanel _layerPanel;
        private SpectatorListPanel _spectatorListPanel;
        private PunkBusterPanel _punkBusterPanel;
        private TextChatModerationPanel _textChatModerationPanel;
        private OptionsPanel _optionsPanel;

        // Cached control references (populated by CacheControls)
        private ItemsControl _serverSidebar;
        private ContentControl _mapListContent;
        private ContentControl _banListContent;
        private ContentControl _reservedSlotsContent;
        private ContentControl _pluginsContent;
        private ContentControl _accountsContent;
        private ContentControl _eventsContent;
        private ContentControl _serverSettingsContent;
        private ContentControl _layerContent;
        private ListBox _consoleLogList;
        private TextBlock _chatLog;
        private ScrollViewer _chatScroller;
        private TextBox _chatInput;
        private ListBox _killFeedList;
        private Canvas _playerGraphCanvas;
        private TextBlock _statusText;
        private Avalonia.Controls.Shapes.Ellipse _statusIndicator;
        private Border _disconnectedOverlay;
        private Border _tabBarBorder;
        private StackPanel _tabBar;
        private Button _layerTabButton;
        private Border _breadcrumbBar;
        private TextBlock _breadcrumbServerName;
        private TextBlock _breadcrumbTabName;
        private TextBlock _breadcrumbPlayers;
        private TextBlock _breadcrumbTickets;
        private TextBlock _breadcrumbPing;
        private Canvas _gridOverlay;
        private Border _dashboardCardsSection;
        private ItemsControl _dashboardServerCards;
        private TextBlock _overlayTitle;
        private TextBlock _overlayIcon;
        private TextBlock _disconnectedSubtext;
        private TextBlock _dashServerName;
        private TextBlock _dashGameType;
        private TextBlock _dashServerVersion;
        private TextBlock _dashMapMode;
        private TextBlock _dashPlayerCount;
        private Border _dashRankedBadge;
        private TextBlock _dashRankedText;
        private Border _dashPbBadge;
        private TextBlock _dashRound;
        private TextBlock _dashUptime;
        private TextBlock _dashRoundTime;
        private TextBlock _dashRegion;
        private TextBlock _dashConnectionInfo;
        private TextBlock _dashGraphRange;
        private Button _connectSelectedButton;
        private Button _disconnectButton;
        private Button _autoConnectButton;
        private Button _editServerButton;
        private Button _removeServerButton;
        private Border[] _ticketBars;
        private TextBlock[] _ticketCounts;
        private Button _viewByScoreBtn;
        private Button _viewBySquadBtn;
        private TextBlock _playerCountSummary;
        private TextBlock _connectionCountText;
        private TextBlock _landingServerCount;
        private TextBlock _landingConnectedCount;
        private TextBlock _landingTotalPlayers;
        private TextBlock _landingSubtitle;
        private TextBlock _landingServersLabel;
        private TextBlock _landingOnlineLabel;
        private TextBlock _landingPlayersLabel;
        private Button _landingAddServerButton;
        private MenuItem _ctxImportServers;
        private ContentPresenter[] _colHeaderPresenters;
        private Grid _teamGrid;
        private TextBox _consoleInput;
        private ListBox _consoleSuggestions;
        // Array-cached controls for indexed lookups
        private Border[] _tabs; // Tab0..Tab13
        private ListBox[] _teamLists; // TeamList1..TeamList4
        private TextBlock[] _teamHeaders; // TeamHeader1..TeamHeader4
        private Border[] _teamPanels; // TeamPanel1..TeamPanel4
        private ListBox _spectatorList;
        private TextBlock _spectatorHeader;
        private Border _spectatorPanel;
        private ListBox _commanderList;
        private TextBlock _commanderHeader;
        private Border _commanderPanel;
        private TextBlock[] _dashTeamScores; // DashTeam1Score, DashTeam2Score

        private void CacheControls()
        {
            _serverSidebar = this.FindControl<ItemsControl>("ServerSidebar");
            _mapListContent = this.FindControl<ContentControl>("MapListContent");
            _banListContent = this.FindControl<ContentControl>("BanListContent");
            _reservedSlotsContent = this.FindControl<ContentControl>("ReservedSlotsContent");
            _pluginsContent = this.FindControl<ContentControl>("PluginsContent");
            _accountsContent = this.FindControl<ContentControl>("AccountsContent");
            _eventsContent = this.FindControl<ContentControl>("EventsContent");
            _serverSettingsContent = this.FindControl<ContentControl>("ServerSettingsContent");
            _layerContent = this.FindControl<ContentControl>("LayerContent");
            _consoleLogList = this.FindControl<ListBox>("ConsoleLogList");
            _chatLog = this.FindControl<TextBlock>("ChatLog");
            _chatScroller = this.FindControl<ScrollViewer>("ChatScroller");
            _chatInput = this.FindControl<TextBox>("ChatInput");
            _killFeedList = this.FindControl<ListBox>("KillFeedList");
            _playerGraphCanvas = this.FindControl<Canvas>("PlayerGraphCanvas");
            _statusText = this.FindControl<TextBlock>("StatusText");
            _statusIndicator = this.FindControl<Avalonia.Controls.Shapes.Ellipse>("StatusIndicator");
            _disconnectedOverlay = this.FindControl<Border>("DisconnectedOverlay");
            _tabBarBorder = this.FindControl<Border>("TabBarBorder");
            _tabBar = this.FindControl<StackPanel>("TabBar");
            _layerTabButton = this.FindControl<Button>("LayerTabButton");
            _breadcrumbBar = this.FindControl<Border>("BreadcrumbBar");
            _breadcrumbServerName = this.FindControl<TextBlock>("BreadcrumbServerName");
            _breadcrumbTabName = this.FindControl<TextBlock>("BreadcrumbTabName");
            _breadcrumbPlayers = this.FindControl<TextBlock>("BreadcrumbPlayers");
            _breadcrumbTickets = this.FindControl<TextBlock>("BreadcrumbTickets");
            _breadcrumbPing = this.FindControl<TextBlock>("BreadcrumbPing");
            _gridOverlay = this.FindControl<Canvas>("GridOverlay");
            _dashboardCardsSection = this.FindControl<Border>("DashboardCardsSection");
            _dashboardServerCards = this.FindControl<ItemsControl>("DashboardServerCards");
            DrawGridOverlay();
            RefreshDashboardCards();
            _overlayTitle = this.FindControl<TextBlock>("OverlayTitle");
            _overlayIcon = this.FindControl<TextBlock>("OverlayIcon");
            _disconnectedSubtext = this.FindControl<TextBlock>("DisconnectedSubtext");
            _dashServerName = this.FindControl<TextBlock>("DashServerName");
            _dashGameType = this.FindControl<TextBlock>("DashGameType");
            _dashServerVersion = this.FindControl<TextBlock>("DashServerVersion");
            _dashMapMode = this.FindControl<TextBlock>("DashMapMode");
            _dashPlayerCount = this.FindControl<TextBlock>("DashPlayerCount");
            _dashRankedBadge = this.FindControl<Border>("DashRankedBadge");
            _dashRankedText = this.FindControl<TextBlock>("DashRankedText");
            _dashPbBadge = this.FindControl<Border>("DashPbBadge");
            _dashRound = this.FindControl<TextBlock>("DashRound");
            _dashUptime = this.FindControl<TextBlock>("DashUptime");
            _dashRoundTime = this.FindControl<TextBlock>("DashRoundTime");
            _dashRegion = this.FindControl<TextBlock>("DashRegion");
            _dashConnectionInfo = this.FindControl<TextBlock>("DashConnectionInfo");
            _dashGraphRange = this.FindControl<TextBlock>("DashGraphRange");
            _connectSelectedButton = this.FindControl<Button>("ConnectSelectedButton");
            _disconnectButton = this.FindControl<Button>("DisconnectButton");
            _autoConnectButton = this.FindControl<Button>("AutoConnectButton");
            _editServerButton = this.FindControl<Button>("EditServerButton");
            _removeServerButton = this.FindControl<Button>("RemoveServerButton");
            _ticketBars = new Border[4];
            _ticketCounts = new TextBlock[4];
            for (int t = 0; t < 4; t++)
            {
                _ticketBars[t] = this.FindControl<Border>($"TicketBar{t + 1}");
                _ticketCounts[t] = this.FindControl<TextBlock>($"TicketCount{t + 1}");
            }
            _viewByScoreBtn = this.FindControl<Button>("ViewByScoreBtn");
            _viewBySquadBtn = this.FindControl<Button>("ViewBySquadBtn");
            _playerCountSummary = this.FindControl<TextBlock>("PlayerCountSummary");
            _connectionCountText = this.FindControl<TextBlock>("ConnectionCountText");
            _landingServerCount = this.FindControl<TextBlock>("LandingServerCount");
            _landingConnectedCount = this.FindControl<TextBlock>("LandingConnectedCount");
            _landingTotalPlayers = this.FindControl<TextBlock>("LandingTotalPlayers");
            _landingSubtitle = this.FindControl<TextBlock>("LandingSubtitle");
            _landingServersLabel = this.FindControl<TextBlock>("LandingServersLabel");
            _landingOnlineLabel = this.FindControl<TextBlock>("LandingOnlineLabel");
            _landingPlayersLabel = this.FindControl<TextBlock>("LandingPlayersLabel");
            _landingAddServerButton = this.FindControl<Button>("LandingAddServerButton");
            _ctxImportServers = this.FindControl<MenuItem>("CtxImportServers");
            _colHeaderPresenters = new ContentPresenter[4];
            for (int t = 0; t < 4; t++)
                _colHeaderPresenters[t] = this.FindControl<ContentPresenter>($"ColHeaderPresenter{t + 1}");
            _teamGrid = this.FindControl<Grid>("TeamGrid");
            _consoleInput = this.FindControl<TextBox>("ConsoleInput");
            _consoleSuggestions = this.FindControl<ListBox>("ConsoleSuggestions");

            // Array-cached controls
            _tabs = new Border[16];
            for (int i = 0; i <= 15; i++)
                _tabs[i] = this.FindControl<Border>($"Tab{i}");

            _teamLists = new ListBox[4];
            _teamHeaders = new TextBlock[4];
            _teamPanels = new Border[4];
            for (int t = 0; t < 4; t++)
            {
                _teamLists[t] = this.FindControl<ListBox>($"TeamList{t + 1}");
                _teamHeaders[t] = this.FindControl<TextBlock>($"TeamHeader{t + 1}");
                _teamPanels[t] = this.FindControl<Border>($"TeamPanel{t + 1}");
            }

            _spectatorList = this.FindControl<ListBox>("SpectatorList");
            _spectatorHeader = this.FindControl<TextBlock>("SpectatorHeader");
            _spectatorPanel = this.FindControl<Border>("SpectatorPanel");
            _commanderList = this.FindControl<ListBox>("CommanderList");
            _commanderHeader = this.FindControl<TextBlock>("CommanderHeader");
            _commanderPanel = this.FindControl<Border>("CommanderPanel");

            // Wire player selection on all player list boxes
            for (int t = 0; t < 4; t++)
            {
                if (_teamLists[t] != null)
                    _teamLists[t].SelectionChanged += OnPlayerListSelectionChanged;
            }
            if (_spectatorList != null)
                _spectatorList.SelectionChanged += OnPlayerListSelectionChanged;
            if (_commanderList != null)
                _commanderList.SelectionChanged += OnPlayerListSelectionChanged;

            _dashTeamScores = new TextBlock[2];
            _dashTeamScores[0] = this.FindControl<TextBlock>("DashTeam1Score");
            _dashTeamScores[1] = this.FindControl<TextBlock>("DashTeam2Score");
        }

        public MainWindow()
        {
            try
            {
                InitializeComponent();
            }
            catch (Exception ex)
            {
                try { System.IO.File.WriteAllText(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "procon-ui-crash.log"), $"InitializeComponent failed:\n{ex}"); } catch { }
                throw;
            }

            try
            {
                PRoCon.Core.Logging.PRoConLogSetup.Initialize(enableConsole: true);

                var log = PRoConLog.CreateLogger("PRoCon.UI");
                log.LogInformation("Commit: {Branch}+{Hash}+{Date}", GitInfo.Branch, GitInfo.CommitHash, GitInfo.CommitDate);
                log.LogInformation("Is dirty build: {Dirty}", GitInfo.IsDirty);

                // Create panel instances
                _mapListPanel = new MapListPanel();
                _banListPanel = new BanListPanel();
                _reservedSlotsPanel = new ReservedSlotsPanel();
                _pluginsPanel = new PluginsPanel();
                _accountsPanel = new AccountsPanel();
                _eventsPanel = new EventsPanel();
                _serverSettingsPanel = new ServerSettingsPanel();
                _playerActionsPanel = new PlayerActionsPanel();
                _playerActionsPanel.OnClearSelectionRequested = () =>
                {
                    foreach (var lb in new ListBox[] { _teamLists[0], _teamLists[1], _teamLists[2], _teamLists[3], _spectatorList, _commanderList })
                        if (lb != null) lb.SelectedItems.Clear();
                };
                _layerPanel = new LayerPanel();
                _spectatorListPanel = new SpectatorListPanel();
                _punkBusterPanel = new PunkBusterPanel();
                _textChatModerationPanel = new TextChatModerationPanel();
                _optionsPanel = new OptionsPanel();
                _optionsPanel.OnLanguageSwitched = OnLanguageSwitched;
            }
            catch (Exception ex)
            {
                try { System.IO.File.WriteAllText(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "procon-ui-crash.log"), $"Panel creation failed:\n{ex}"); } catch { }
                throw;
            }

            // Set window icon for both title bar and taskbar
            try
            {
                var uri = new Uri("avares://PRoCon.UI/procon.ico");
                this.Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(uri));
            }
            catch { }

            this.Opened += MainWindow_Opened;
        }

        protected override void OnClosing(Avalonia.Controls.WindowClosingEventArgs e)
        {
            _playerListTimer?.Stop();

            // Cancel all pending retry tasks
            foreach (var cts in _retryTokens.Values)
            {
                try { cts?.Cancel(); cts?.Dispose(); } catch { }
            }
            _retryTokens.Clear();

            // IPCheckService disposed by PRoConApplication.Shutdown()
            foreach (var entry in _servers)
            {
                entry.ConsoleLogger?.Dispose();
                entry.ConsoleLogger = null;
            }
            try { _application?.Shutdown(); } catch { }
            base.OnClosing(e);

            // Force exit — ensures no lingering threads keep the process alive
            Environment.Exit(0);
        }

        private PRoConClient GetClient(string hostPort)
        {
            if (_application != null && _application.Connections.Contains(hostPort))
                return _application.Connections[hostPort];
            return null;
        }

        private PRoConClient SelectedClient => _selectedServer != null ? GetClient(_selectedServer.HostPort) : null;

        // --- Initialization ---

        private void MainWindow_Opened(object sender, EventArgs e)
        {
            try
            {
                if (_application == null)
                {
                    _application = new PRoConApplication(false, new string[0]);
                    _application.Execute();
                    PRoCon.UI.Services.Loc.Initialize();
                    // Restore saved language preference
                    if (_application.CurrentLanguage != null)
                    {
                        string langCode = _application.CurrentLanguage.FileName?.Replace(".loc", "") ?? "au";
                        PRoCon.UI.Services.Loc.SetLanguage(langCode);
                    }
                }

                // Note: CacheControls() is called at the end of this method.
                // For these early assignments, use FindControl directly since cache isn't populated yet.
                var serverSidebar = this.FindControl<ItemsControl>("ServerSidebar");
                if (serverSidebar != null)
                    serverSidebar.ItemsSource = _servers;

                // Wire panels into ContentControls
                var mapContent = this.FindControl<ContentControl>("MapListContent");
                if (mapContent != null) mapContent.Content = _mapListPanel;
                var banContent = this.FindControl<ContentControl>("BanListContent");
                if (banContent != null) banContent.Content = _banListPanel;
                var reservedContent = this.FindControl<ContentControl>("ReservedSlotsContent");
                if (reservedContent != null) reservedContent.Content = _reservedSlotsPanel;
                var pluginsContent = this.FindControl<ContentControl>("PluginsContent");
                if (pluginsContent != null) pluginsContent.Content = _pluginsPanel;
                var accountsContent = this.FindControl<ContentControl>("AccountsContent");
                if (accountsContent != null) accountsContent.Content = _accountsPanel;
                var eventsContent = this.FindControl<ContentControl>("EventsContent");
                if (eventsContent != null) eventsContent.Content = _eventsPanel;
                var settingsContent = this.FindControl<ContentControl>("ServerSettingsContent");
                if (settingsContent != null) settingsContent.Content = _serverSettingsPanel;
                var layerContent = this.FindControl<ContentControl>("LayerContent");
                if (layerContent != null) layerContent.Content = _layerPanel;
                var spectatorContent = this.FindControl<ContentControl>("SpectatorContent");
                if (spectatorContent != null) spectatorContent.Content = _spectatorListPanel;
                var pbContent = this.FindControl<ContentControl>("PunkBusterContent");
                if (pbContent != null) pbContent.Content = _punkBusterPanel;
                var textChatModContent = this.FindControl<ContentControl>("TextChatModerationContent");
                if (textChatModContent != null) textChatModContent.Content = _textChatModerationPanel;
                var playerActionsContent = this.FindControl<ContentControl>("PlayerActionsContent");
                if (playerActionsContent != null) playerActionsContent.Content = _playerActionsPanel;
                // Options panel is shown in a dialog, not embedded in tabs

                // Load existing connections
                foreach (PRoConClient client in _application.Connections)
                {
                    var entry = EnsureServerEntry(client.HostNamePort);
                    WireClientEvents(client, entry);

                    if (client.CurrentServerInfo?.ServerName != null)
                        entry.ServerName = client.CurrentServerInfo.ServerName;

                    // Set game type from live client or cached value
                    if (client.Game != null && !string.IsNullOrEmpty(client.Game.GameType))
                        entry.GameType = client.Game.GameType;
                    else if (!string.IsNullOrEmpty(client.CachedGameType))
                        entry.GameType = client.CachedGameType;
                    if (!string.IsNullOrEmpty(client.Nickname))
                        entry.Nickname = client.Nickname;
                    if (client.CurrentServerInfo != null)
                    {
                        entry.PlayerCount = client.CurrentServerInfo.PlayerCount;
                        entry.MaxPlayerCount = client.CurrentServerInfo.MaxPlayerCount;
                        entry.LastServerInfo = client.CurrentServerInfo;
                    }

                    if (client.Game != null && client.Game.IsLoggedIn)
                        entry.State = ServerConnectionState.Connected;
                    else if (client.AutomaticallyConnect && client.State != PRoCon.Core.Remote.ConnectionState.Connected)
                    {
                        // Trigger immediate connect instead of waiting for the 20s reconnect timer
                        entry.State = ServerConnectionState.Connecting;
                        Task.Run(() => client.Connect());
                    }
                }

                UpdateConnectionCount();
                UpdateContentVisibility();

                // IP check service is shared from PRoConApplication

                // Listen for new connections
                _application.Connections.ConnectionAdded += conn =>
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        var entry = EnsureServerEntry(conn.HostNamePort);
                        WireClientEvents(conn, entry);
                        UpdateConnectionCount();
                    });
                };

                CacheControls();
                ApplyLocalization();

                // Start adaptive polling: 1-second master tick checks per-server schedules (5s–30s)
                _playerListTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _playerListTimer.Tick += PlayerListTimer_Tick;
                _playerListTimer.Start();

                // Start update checker
                try
                {
                    string infoVersion = System.Reflection.Assembly.GetEntryAssembly()?
                        .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?
                        .InformationalVersion ?? "2.0.0";
                    // Strip git metadata appended to InformationalVersion by Directory.Build.targets
                    int plusIdx = infoVersion.IndexOf('+');
                    if (plusIdx >= 0)
                        infoVersion = infoVersion.Substring(0, plusIdx);
                    var versionRun = Avalonia.Controls.NameScope.GetNameScope(this)?.Find<Avalonia.Controls.Documents.Run>("VersionRun");
                    if (versionRun != null) versionRun.Text = $"v{infoVersion}-{GitInfo.CommitShortHash}";
                }
                catch { }
            }
            catch (Exception ex)
            {
                System.Console.Error.WriteLine($"MainWindow_Opened failed: {ex}");
                try { System.IO.File.WriteAllText(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "procon-ui-crash.log"), $"Opened failed:\n{ex}"); } catch { }
            }
        }

        private void PlayerListTimer_Tick(object sender, EventArgs e)
        {
            DateTime now = DateTime.Now;

            foreach (var entry in _servers)
            {
                if (!_healthTrackers.TryGetValue(entry.HostPort, out var tracker))
                {
                    tracker = new ConnectionHealthTracker();
                    _healthTrackers[entry.HostPort] = tracker;
                }

                // Check if this server is due for a poll
                if (now < tracker.LastPollTime + tracker.CurrentInterval)
                    continue;

                var client = GetClient(entry.HostPort);
                if (client?.Game == null || !client.Game.IsLoggedIn)
                {
                    // Not connected — set long interval and skip
                    tracker.Evaluate(null);
                    tracker.LastPollTime = now;
                    continue;
                }

                // Evaluate connection health and adjust interval
                tracker.Evaluate(client.Game.Connection);
                tracker.LastPollTime = now;

                client.Game.SendAdminListPlayersPacket(new CPlayerSubset(CPlayerSubset.PlayerSubsetType.All));
                client.Game.SendServerinfoPacket();
            }

            // Refresh dashboard cards every 5 seconds when visible
            if (_disconnectedOverlay?.IsVisible == true && now.Second % 5 == 0)
                RefreshDashboardCards();
        }

        private void EnsureServer(string host, ushort port, string password, bool autoConnect = true)
        {
            string hostPort = $"{host}:{port}";
            if (!_application.Connections.Contains(hostPort))
                _application.AddConnection(host, port, "default", password);
            var entry = EnsureServerEntry(hostPort);
            var client = GetClient(hostPort);
            if (client != null)
            {
                WireClientEvents(client, entry);
                if (autoConnect)
                {
                    entry.State = ServerConnectionState.Connecting;
                    client.AutomaticallyConnect = true;
                }
            }
        }

        private ServerEntry EnsureServerEntry(string hostPort)
        {
            if (_serverLookup.TryGetValue(hostPort, out var existing))
                return existing;

            var entry = new ServerEntry { HostPort = hostPort };
            _servers.Add(entry);
            _serverLookup[hostPort] = entry;
            return entry;
        }

        private readonly HashSet<string> _wiredClients = new HashSet<string>();
        private readonly Dictionary<string, CancellationTokenSource> _retryTokens = new Dictionary<string, CancellationTokenSource>();

        private void WireClientEvents(PRoConClient client, ServerEntry entry)
        {
            if (!_wiredClients.Add(client.HostNamePort))
                return; // Already wired

            client.ConnectAttempt += sender => OnClientEvent(entry, () =>
            {
                entry.State = ServerConnectionState.Connecting;
                if (_selectedServer == entry)
                {
                    UpdateStatus("WarningBrush", $"Connecting to {entry.HostPort}...");
                    UpdateSidebarButtons();
                    UpdateContentVisibility();
                }
            });

            client.ConnectSuccess += sender => OnClientEvent(entry, () =>
            {
                entry.State = ServerConnectionState.Connecting;
                if (_selectedServer == entry)
                {
                    UpdateStatus("WarningBrush", "Connected, logging in...");
                    UpdateContentVisibility();
                }
            });

            client.ConnectionClosed += sender => OnClientEvent(entry, () =>
            {
                entry.State = ServerConnectionState.Disconnected;
                if (_selectedServer == entry)
                {
                    UpdateStatus("ErrorBrush", "Disconnected");
                    UpdateSidebarButtons();
                    UpdateContentVisibility();
                }
            });

            client.LoginAttempt += sender => OnClientEvent(entry, () =>
            {
                entry.State = ServerConnectionState.Connecting;
                if (_selectedServer == entry)
                    UpdateServerInfoPanel("Authenticating...", "Sending RCON credentials...");
            });

            client.Login += sender => OnClientEvent(entry, () =>
            {
                entry.State = ServerConnectionState.Connected;
                if (_selectedServer == entry)
                {
                    UpdateStatus("SuccessBrush", $"Logged in to {entry.HostPort}");
                    UpdateSidebarButtons();
                    UpdateContentVisibility();
                    SwitchTab(6); // Show dashboard on connect
                }

                // Reset polling interval to 5s on (re)connect
                if (_healthTrackers.TryGetValue(entry.HostPort, out var tracker))
                    tracker.Reset();

                // Request supported commands and immediate player list on login
                if (client.Game != null)
                {
                    entry._pendingAdminHelp = true;
                    client.SendRequest(new List<string> { "admin.help" });
                    client.Game.SendAdminListPlayersPacket(new CPlayerSubset(CPlayerSubset.PlayerSubsetType.All));
                    client.Game.SendServerinfoPacket();
                }
            });

            client.Logout += sender => OnClientEvent(entry, () =>
            {
                entry.State = ServerConnectionState.Disconnected;
                if (_selectedServer == entry)
                {
                    UpdateStatus("WarningBrush", "Logged out");
                    UpdateSidebarButtons();
                    UpdateContentVisibility();
                }
            });

            // Wire console RCON traffic — retry multiple times as Console may init late
            WireConsoleEvents(client, entry);
            var retryCts = new CancellationTokenSource();
            _retryTokens[entry.HostPort] = retryCts;
            foreach (int delay in new[] { 2000, 5000, 10000, 20000 })
            {
                var token = retryCts.Token;
                System.Threading.Tasks.Task.Delay(delay, token).ContinueWith(_ =>
                    Dispatcher.UIThread.Post(() => WireConsoleEvents(client, entry)),
                    TaskContinuationOptions.OnlyOnRanToCompletion);
            }

            client.GameTypeDiscovered += sender =>
            {
                if (sender.Game != null)
                {
                    WireGameEvents(sender.Game, entry);
                    Dispatcher.UIThread.Post(() => { entry.GameType = sender.Game.GameType ?? ""; });
                }
                // Also try wiring console when game type discovered
                Dispatcher.UIThread.Post(() => WireConsoleEvents(client, entry));
            };

            // Wire PunkBuster player info for IP tracking
            client.PunkbusterPlayerInfo += (sender, pbInfo) =>
            {
                if (!string.IsNullOrEmpty(pbInfo.SoldierName) && !string.IsNullOrEmpty(pbInfo.Ip))
                {
                    string ip = pbInfo.Ip;
                    int colonIdx = ip.IndexOf(':');
                    if (colonIdx > 0) ip = ip.Substring(0, colonIdx);
                    entry.PlayerIPs[pbInfo.SoldierName] = ip;

                    // Async IP check — fire and forget, updates UI when done
                    if (_application?.IPCheckService != null)
                    {
                        _ = RunIPCheckAsync(entry, pbInfo.SoldierName, ip);
                    }
                }
            };

            if (client.Game != null)
                WireGameEvents(client.Game, entry);
        }

        private async System.Threading.Tasks.Task RunIPCheckAsync(ServerEntry entry, string soldierName, string ip)
        {
            try
            {
                var result = await _application?.IPCheckService.LookupAsync(ip);
                if (result == null) return;

                Dispatcher.UIThread.Post(() =>
                {
                    // Update the player via fast lookup
                    if (entry.PlayerLookup.TryGetValue(soldierName, out var player))
                    {
                        player.Country = result.CountryName;
                        player.CountryCode = result.CountryCode;
                        player.IsVPN = result.IsVPN;
                        player.IsProxy = result.IsProxy;
                        player.IP = ip;
                        LoadFlagImage(player);
                    }
                });
            }
            catch { }
        }

        private readonly ConcurrentDictionary<string, int> _flagRetryCount = new(StringComparer.OrdinalIgnoreCase);

        private void LoadFlagImage(PlayerDisplayInfo player)
        {
            if (string.IsNullOrEmpty(player.CountryCode) || player.FlagImage != null)
                return;

            var cache = _application?.FlagImageCache;
            if (cache == null) return;

            string path = cache.GetFlagPath(player.CountryCode);
            if (path != null)
            {
                try
                {
                    player.FlagImage = new Avalonia.Media.Imaging.Bitmap(path);
                }
                catch { }
            }
            else
            {
                // Flag is being downloaded — retry after a short delay (max 3 attempts)
                int retries = _flagRetryCount.AddOrUpdate(player.CountryCode, 1, (_, v) => v + 1);
                if (retries <= 3)
                {
                    Avalonia.Threading.DispatcherTimer.RunOnce(() => LoadFlagImage(player),
                        System.TimeSpan.FromSeconds(2));
                }
            }
        }

        private void OnClientEvent(ServerEntry entry, Action action)
        {
            Dispatcher.UIThread.Post(action);
        }

        private readonly HashSet<string> _wiredConsoles = new HashSet<string>();
        private readonly HashSet<ServerEntry> _wiredGameEntries = new HashSet<ServerEntry>();

        private static readonly System.Text.RegularExpressions.Regex ColorCodeRegex =
            new System.Text.RegularExpressions.Regex(@"\^[0-9a-zA-Z]", System.Text.RegularExpressions.RegexOptions.Compiled);

        private static readonly Avalonia.Media.IBrush DefaultConsoleBrush =
            new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#c8d8e8"));

        private static Avalonia.Media.IBrush GetColorBrushForCode(string code)
        {
            return code switch
            {
                "^0" => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#263238")),  // black
                "^1" => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#ff3c3c")),  // red
                "^2" => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#00ff88")),  // green
                "^3" => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#ffaa00")),  // yellow/orange
                "^4" => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#00c8ff")),  // blue
                "^5" => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#00bcd4")),  // cyan
                "^6" => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#ce93d8")),  // magenta
                "^7" => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#c8d8e8")),  // white
                "^8" => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#557799")),  // gray
                "^9" => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#f48fb1")),  // pink
                _ => null
            };
        }

        private static readonly string[] ErrorResponses = {
            "InvalidArguments", "InvalidPlayerName", "InvalidTeamId", "InvalidSquadId",
            "InvalidPassword", "PlayerNotFound", "InvalidMapName", "InvalidGameModeOnMap",
            "InvalidRoundsPerMap", "InvalidCommand", "UnknownCommand", "LogInRequired",
            "CommandIsReadOnly", "TooLongMessage", "SetTooLongMessage",
            "ServerFull", "InvalidBanIdType", "BanListFull", "MapListFull"
        };

        private static ConsoleLine ParseConsoleLine(string rawText, string displayPrefix)
        {
            string cleanText = ColorCodeRegex.Replace(rawText, "");
            string displayText = $"{displayPrefix}{cleanText}";

            // Check for error responses
            bool isError = false;
            foreach (string err in ErrorResponses)
            {
                if (cleanText.Contains(err))
                {
                    isError = true;
                    break;
                }
            }

            if (isError)
            {
                return new ConsoleLine
                {
                    Text = displayText,
                    RawText = rawText,
                    ColorBrush = ResolveThemeBrush("ErrorBrush") ?? new SolidColorBrush(Color.Parse("#ff3c3c")),
                    Weight = Avalonia.Media.FontWeight.Bold
                };
            }

            // Find the first color code to determine line color
            Avalonia.Media.IBrush brush = DefaultConsoleBrush;
            bool bold = false;

            var match = ColorCodeRegex.Match(rawText);
            while (match.Success)
            {
                string code = match.Value.ToLowerInvariant();
                if (code == "^b")
                {
                    bold = true;
                }
                else if (code == "^n" || code == "^i")
                {
                    // normal/italic - skip
                }
                else
                {
                    var codeBrush = GetColorBrushForCode(code);
                    if (codeBrush != null)
                    {
                        brush = codeBrush;
                        break; // Use the first color code found
                    }
                }
                match = match.NextMatch();
            }

            return new ConsoleLine
            {
                Text = displayText,
                RawText = rawText,
                ColorBrush = brush,
                Weight = bold ? Avalonia.Media.FontWeight.Bold : Avalonia.Media.FontWeight.Normal
            };
        }

        private void EnsureConsoleLogger(PRoConClient client, ServerEntry entry)
        {
            if (entry.ConsoleLogger != null) return;
            try
            {
                string safeHostPort = client.HostNamePort.Replace(":", "_");
                string logDir = Path.Combine(PRoCon.Core.ProConPaths.LogsDirectory, safeHostPort);
                entry.ConsoleLogger = new ConsoleFileLogger(logDir);
            }
            catch
            {
                // Non-critical - continue without file logging
            }
        }

        private void WireConsoleEvents(PRoConClient client, ServerEntry entry)
        {
            if (client?.Console == null) return;
            if (!_wiredConsoles.Add(client.HostNamePort)) return; // Already wired

            EnsureConsoleLogger(client, entry);

            client.Console.WriteConsole += (dtLoggedTime, strLoggedText) => Dispatcher.UIThread.Post(() =>
            {
                string timestamp = dtLoggedTime.ToString("HH:mm:ss");
                var line = ParseConsoleLine(strLoggedText, $"[{timestamp}] ");

                entry.ConsoleLines.Add(line);

                // Parse admin.help response: single line "OK cmd1 cmd2 cmd3 ..."
                if (entry._pendingAdminHelp)
                {
                    string clean = ColorCodeRegex.Replace(strLoggedText, "").Trim();
                    if (clean.StartsWith("OK ") && clean.Contains("admin.help"))
                    {
                        entry._pendingAdminHelp = false;
                        var parts = clean.Split(' ');
                        foreach (string part in parts)
                        {
                            if (part != "OK" && part.Contains('.'))
                                entry.SupportedCommands.Add(part);
                        }
                    }
                }

                // Log to file
                entry.ConsoleLogger?.WriteLine(line.Text);

                // Cap at ~2000 lines (batch trim to avoid N individual re-layouts)
                if (entry.ConsoleLines.Count > 2200)
                {
                    var keep = entry.ConsoleLines.Skip(entry.ConsoleLines.Count - 1500).ToList();
                    entry.ConsoleLines.Clear();
                    foreach (var item in keep)
                        entry.ConsoleLines.Add(item);
                }

                if (_selectedServer == entry)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        try
                        {
                            if (_consoleLogList != null && _consoleLogList.ItemCount > 0)
                                _consoleLogList.ScrollIntoView(_consoleLogList.ItemCount - 1);
                        }
                        catch { }
                    }, Avalonia.Threading.DispatcherPriority.Background);
                }
            });
        }

        private void WireGameEvents(FrostbiteClient game, ServerEntry entry)
        {
            if (!_wiredGameEntries.Add(entry))
                return;
            game.ServerInfo += (sender, info) => Dispatcher.UIThread.Post(() =>
            {
                string name = info.ServerName ?? "Unknown Server";
                string map = info.Map ?? "Unknown";
                string mode = info.GameMode ?? "Unknown";

                entry.ServerName = name;
                entry.GameType = sender.GameType ?? "";
                entry.State = ServerConnectionState.Connected;

                // Cache game type for offline .def loading on next startup
                var client = GetClient(entry.HostPort);
                if (client != null && !string.IsNullOrEmpty(sender.GameType))
                {
                    client.CachedGameType = sender.GameType;
                    _application.SaveMainConfig();
                }
                entry.LastServerInfo = info;
                entry.PlayerCount = info.PlayerCount;
                entry.MaxPlayerCount = info.MaxPlayerCount;
                SortAndGroupServers();
                entry.GameVersion = sender.FriendlyVersionNumber ?? sender.VersionNumber ?? "";

                // Resolve team names from game data
                var infoClient = GetClient(entry.HostPort);
                if (infoClient != null && !string.IsNullOrEmpty(info.Map))
                {
                    for (int t = 1; t <= 4; t++)
                    {
                        string teamName = infoClient.GetLocalizedTeamName(t, info.Map, info.GameMode);
                        entry.TeamNames[t] = !string.IsNullOrEmpty(teamName) ? teamName : $"Team {t}";
                    }
                }

                // Update ticket scores
                if (info.TeamScores != null)
                {
                    foreach (var ts in info.TeamScores)
                    {
                        if (ts.TeamID >= 1 && ts.TeamID <= 4)
                            entry.TeamTickets[ts.TeamID] = ts.Score;
                    }
                    if (info.TeamScores.Count > 0 && info.TeamScores[0].WinningScore > 0)
                        entry.TargetTickets = info.TeamScores[0].WinningScore;
                }

                // Track player count history
                entry.PlayerHistory.Add((DateTime.Now, info.PlayerCount));
                // Keep last 60 minutes of data
                var cutoff = DateTime.Now.AddMinutes(-60);
                while (entry.PlayerHistory.Count > 0 && entry.PlayerHistory[0].Time < cutoff)
                    entry.PlayerHistory.RemoveAt(0);

                if (_selectedServer == entry)
                {
                    UpdateStatus("SuccessBrush", name);
                    UpdateServerInfoPanel(name, $"{map} — {mode} — {info.PlayerCount}/{info.MaxPlayerCount} players");
                    UpdateDashboard(entry, sender);
                }

                UpdateConnectionCount();
                UpdateLandingStats();
                // Refresh dashboard cards if landing page is visible
                if (_disconnectedOverlay?.IsVisible == true) RefreshDashboardCards();
            });

            game.PlayerJoin += (sender, playerName) => Dispatcher.UIThread.Post(() =>
            {
                AppendChat(entry, $"[Join] {playerName} joined the server");
                if (_selectedServer == entry)
                    RefreshPlayerList();
            });

            game.PlayerLeft += (sender, playerName, info) => Dispatcher.UIThread.Post(() =>
            {
                AppendChat(entry, $"[Leave] {playerName} left the server");
                if (_selectedServer == entry)
                    RefreshPlayerList();
            });

            game.PlayerKilled += (sender, killer, victim, weapon, headshot, killerPos, victimPos) => Dispatcher.UIThread.Post(() =>
            {
                string hs = headshot ? " [HS]" : "";
                string feedLine = $"{killer} [{weapon}] {victim}{hs}";
                entry.KillFeed.Insert(0, feedLine);
                while (entry.KillFeed.Count > 50)
                    entry.KillFeed.RemoveAt(entry.KillFeed.Count - 1);

                // Semi-live stats: increment kills/deaths and mark victim dead
                // Skip kill increment on suicide (killer == victim)
                if (!string.IsNullOrEmpty(killer)
                    && !string.Equals(killer, victim, StringComparison.OrdinalIgnoreCase)
                    && entry.PlayerLookup.TryGetValue(killer, out var killerInfo))
                    killerInfo.Kills++;
                if (!string.IsNullOrEmpty(victim) && entry.PlayerLookup.TryGetValue(victim, out var victimInfo))
                {
                    victimInfo.Deaths++;
                    victimInfo.IsAlive = false;
                }
            });

            game.PlayerSpawned += (sender, soldierName, kit, weapons, specializations) => Dispatcher.UIThread.Post(() =>
            {
                if (entry.PlayerLookup.TryGetValue(soldierName, out var spawnedPlayer))
                    spawnedPlayer.IsAlive = true;
            });

            game.Chat += (sender, rawChat) => Dispatcher.UIThread.Post(() =>
            {
                if (rawChat.Count >= 3)
                {
                    string source = rawChat[0];
                    string message = rawChat[1];
                    string target = rawChat[2];
                    AppendChat(entry, $"[{target}] {source}: {message}");
                }
            });

            game.ListPlayers += (sender, players, subset) =>
            {
                // Snapshot the collection immediately on the event-raising thread
                // to avoid "collection was modified" if the network layer mutates it later
                var playerSnapshot = players.ToList();
                Dispatcher.UIThread.Post(() =>
            {
                // Clear all teams, spectators, commanders
                for (int t = 1; t <= 4; t++)
                    entry.TeamPlayers[t].Clear();
                entry.Spectators.Clear();
                entry.Commanders.Clear();

                // Snapshot existing lookup for preserving IP/country data
                var previousLookup = new Dictionary<string, PlayerDisplayInfo>(entry.PlayerLookup, StringComparer.OrdinalIgnoreCase);
                entry.PlayerLookup.Clear();

                // Sort players into teams, spectators, or commanders
                foreach (var player in playerSnapshot)
                {
                    var display = new PlayerDisplayInfo
                    {
                        Name = player.SoldierName,
                        ClanTag = player.ClanTag,
                        TeamID = player.TeamID,
                        Score = player.Score,
                        Kills = player.Kills,
                        Deaths = player.Deaths,
                        Ping = player.Ping,
                        Squad = player.SquadID,
                        PlayerType = player.Type,
                        IsAlive = true, // Full sync resets alive state
                        GUID = player.GUID ?? ""
                    };

                    // Preserve IP/country data from previous refresh
                    if (previousLookup.TryGetValue(player.SoldierName, out var prev))
                    {
                        display.IP = prev.IP;
                        display.Country = prev.Country;
                        display.CountryCode = prev.CountryCode;
                        display.IsVPN = prev.IsVPN;
                        display.IsProxy = prev.IsProxy;
                        display.FlagImage = prev.FlagImage;
                        if (string.IsNullOrEmpty(display.GUID) && !string.IsNullOrEmpty(prev.GUID))
                            display.GUID = prev.GUID;
                    }

                    // Mark new joins for visual feedback
                    if (!previousLookup.ContainsKey(player.SoldierName))
                        display.IsNewJoin = true;

                    entry.PlayerLookup[player.SoldierName] = display;

                    // Type: 0=player, 1=spectator, 2=commander
                    if (player.Type == 1)
                    {
                        entry.Spectators.Add(display);
                    }
                    else if (player.Type == 2)
                    {
                        entry.Commanders.Add(display);
                    }
                    else
                    {
                        int teamId = player.TeamID;
                        if (teamId < 1 || teamId > 4) teamId = 1;
                        entry.TeamPlayers[teamId].Add(display);
                    }
                }

                // Sort each team by score descending (in-place to preserve list reference)
                for (int t = 1; t <= 4; t++)
                    entry.TeamPlayers[t].Sort((a, b) => b.Score.CompareTo(a.Score));

                // Also keep flat list for backward compat
                var items = new List<string>();
                foreach (var player in playerSnapshot)
                    items.Add($"{player.SoldierName}  —  Score: {player.Score}  K/D: {player.Kills}/{player.Deaths}  Squad: {player.SquadID}  Team: {player.TeamID}");
                entry.PlayerItems = items;

                if (_selectedServer == entry)
                    UpdateTeamPanels(entry);
            });
            };
        }

        // --- Tab Switching ---

        private void OnTabClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tagStr && int.TryParse(tagStr, out int tabIndex))
                SwitchTab(tabIndex);
        }

        private void SwitchTab(int index)
        {
            // Block Layer tab for layer connections
            if (index == 12 && _selectedServer?.IsLayerConnection == true)
                return;

            _activeTab = index;
            for (int i = 0; i <= 15; i++)
            {
                if (_tabs[i] != null) _tabs[i].IsVisible = (i == index);
            }

            if (_tabBar != null)
            {
                foreach (var child in _tabBar.Children)
                {
                    if (child is Button tabBtn && tabBtn.Tag is string ts && int.TryParse(ts, out int ti))
                    {
                        bool isActive = ti == index;
                        tabBtn.Foreground = isActive ? ThemeBrush("PrimaryBrush") : ThemeBrush("TextDisabledBrush");
                        tabBtn.FontWeight = isActive ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal;
                        tabBtn.BorderBrush = isActive ? ThemeBrush("PrimaryBrush") : Brushes.Transparent;
                        tabBtn.Background = isActive ? ThemeBrush("NavActiveBackgroundBrush") : Brushes.Transparent;
                    }
                }
            }

            UpdateBreadcrumb();

            // Auto-scroll console to bottom when switching to Console tab
            if (index == 11)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    try
                    {
                        if (_consoleLogList != null && _consoleLogList.ItemCount > 0)
                            _consoleLogList.ScrollIntoView(_consoleLogList.ItemCount - 1);
                    }
                    catch { }
                }, Avalonia.Threading.DispatcherPriority.Background);
            }
        }

        // --- Server Selection & Connection ---

        private void OnGoHome(object sender, RoutedEventArgs e)
        {
            // Deselect server, show landing page
            _selectedServer = null;
            ClearServerContext();
            UpdateStatus("TextSecondaryBrush", $"PRoCon Frostbite v{System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "2.0.0"}");
            UpdateSidebarButtons();
            UpdateContentVisibility();
            RefreshDashboardCards();
        }

        private void RefreshDashboardCards()
        {
            if (_dashboardServerCards == null || _dashboardCardsSection == null) return;

            var cards = new List<Control>();
            foreach (var entry in _servers)
            {
                if (entry.State == ServerConnectionState.Disconnected && entry.ServerName == null)
                    continue; // Skip servers we've never connected to

                var client = _application?.Connections?[entry.HostPort];
                var info = client?.CurrentServerInfo;

                // Resolve friendly names via GameData lookup
                string name = entry.ServerName ?? entry.HostPort;
                string friendlyMap = info != null ? (GameData.GetMapName(info.Map ?? "") ?? info.Map ?? "") : "";
                string friendlyMode = info != null ? (GameData.GetModeName(info.GameMode ?? "") ?? info.GameMode ?? "") : "";
                string mapMode = info != null ? $"{friendlyMap} — {friendlyMode}" : entry.HostPort;
                string players = info != null ? $"{info.PlayerCount}/{info.MaxPlayerCount}" : "--";
                string game = entry.GameType ?? "?";
                bool connected = entry.State == ServerConnectionState.Connected;
                bool connecting = entry.State == ServerConnectionState.Connecting;

                // Build card
                var card = new Border
                {
                    Width = 280,
                    Margin = new Avalonia.Thickness(4),
                    BorderThickness = new Avalonia.Thickness(1),
                    BorderBrush = connected ? ThemeBrush("GlassBorderBrush") : ThemeBrush("BorderSubtleBrush"),
                    Background = ThemeBrush("GlassPanelBrush"),
                    CornerRadius = new Avalonia.CornerRadius(3),
                    BoxShadow = new Avalonia.Media.BoxShadows(new Avalonia.Media.BoxShadow { Blur = 16, Color = Color.Parse("#66000000") }),
                    Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                    Tag = entry,
                };
                card.PointerPressed += (s, args) =>
                {
                    if (s is Border b && b.Tag is ServerEntry srv)
                    {
                        _selectedServer = srv;
                        LoadServerView(srv);
                        UpdateSidebarButtons();
                        UpdateContentVisibility();
                        if (srv.IsConnected) SwitchTab(6);
                    }
                };

                var cardContent = new DockPanel();

                // Header
                var header = new Border
                {
                    Background = ThemeBrush("GlassHeaderBrush"),
                    BorderBrush = ThemeBrush("BorderBrush"),
                    BorderThickness = new Avalonia.Thickness(0, 0, 0, 1),
                    Padding = new Avalonia.Thickness(12, 8),
                };
                var headerPanel = new DockPanel();

                // Status dot
                var statusDot = new Avalonia.Controls.Shapes.Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Fill = connected ? ThemeBrush("ConnectedBrush")
                         : connecting ? ThemeBrush("WarningBrush")
                         : ThemeBrush("DisconnectedBrush"),
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    Margin = new Avalonia.Thickness(0, 0, 8, 0),
                };
                if (connected) statusDot.Classes.Add("pulse-dot");

                var nameText = new TextBlock
                {
                    Text = name,
                    FontSize = 12,
                    FontWeight = Avalonia.Media.FontWeight.SemiBold,
                    Foreground = ThemeBrush("TextPrimaryBrush"),
                    TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                };

                var playerText = new TextBlock
                {
                    Text = players,
                    FontSize = 14,
                    FontWeight = Avalonia.Media.FontWeight.Bold,
                    Foreground = connected ? ThemeBrush("PrimaryBrush") : ThemeBrush("TextDisabledBrush"),
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    Margin = new Avalonia.Thickness(8, 0, 0, 0),
                };
                DockPanel.SetDock(playerText, Avalonia.Controls.Dock.Right);

                headerPanel.Children.Add(playerText);
                headerPanel.Children.Add(statusDot);
                headerPanel.Children.Add(nameText);
                header.Child = headerPanel;
                DockPanel.SetDock(header, Avalonia.Controls.Dock.Top);
                cardContent.Children.Add(header);

                // Body
                var body = new StackPanel
                {
                    Margin = new Avalonia.Thickness(12, 8),
                    Spacing = 2,
                };
                body.Children.Add(new TextBlock
                {
                    Text = mapMode,
                    FontSize = 10,
                    Foreground = ThemeBrush("TextSecondaryBrush"),
                    TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
                });
                var badgePanel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6, Margin = new Avalonia.Thickness(0, 4, 0, 0) };
                badgePanel.Children.Add(new TextBlock
                {
                    Text = game,
                    FontSize = 9,
                    Foreground = ThemeBrush("PrimaryBrush"),
                });
                badgePanel.Children.Add(new TextBlock
                {
                    Text = connected ? "ONLINE" : connecting ? "CONNECTING" : "OFFLINE",
                    FontSize = 9,
                    Foreground = connected ? ThemeBrush("SuccessBrush")
                               : connecting ? ThemeBrush("WarningBrush")
                               : ThemeBrush("TextDisabledBrush"),
                });
                body.Children.Add(badgePanel);
                cardContent.Children.Add(body);

                card.Child = cardContent;
                cards.Add(card);
            }

            _dashboardCardsSection.IsVisible = cards.Count > 0;
            _dashboardServerCards.ItemsSource = cards;
        }

        private async void OnShowConnectForm(object sender, RoutedEventArgs e)
        {
            var dialog = new AddServerDialog();
            await dialog.ShowDialog(this);

            if (!dialog.Confirmed) return;

            string host = dialog.Host;
            ushort port = dialog.Port;
            string password = dialog.Password;
            string username = dialog.Username;
            bool isLayer = dialog.IsLayerConnection;
            string hostPort = $"{host}:{port}";

            UpdateStatus("WarningBrush", $"Connecting to {hostPort}...");

            try
            {
                if (isLayer)
                {
                    // Layer connection — connect to remote PRoCon via SignalR
                    // For now, use the same RCON connection path with username as the account
                    // The layer protocol will be handled at the PRoConClient level
                    var entry = EnsureServerEntry(hostPort);
                    entry.GameType = "Layer";
                    entry.IsLayerConnection = true;
                    entry.LayerUsername = username;

                    PRoConClient client;
                    if (_application.Connections.Contains(hostPort))
                    {
                        client = _application.Connections[hostPort];
                    }
                    else
                    {
                        client = _application.AddConnection(host, port, username, password);
                    }

                    if (client != null)
                    {
                        WireClientEvents(client, entry);
                        _selectedServer = entry;
                        entry.State = ServerConnectionState.Connecting;
                        client.AutomaticallyConnect = true;

                        // _selectedServer already set above

                        LoadServerView(entry);
                        UpdateSidebarButtons();
                        UpdateContentVisibility();
                        UpdateConnectionCount();

                        _application.SaveMainConfig();
                    }
                }
                else
                {
                    // Direct RCON connection
                    PRoConClient client;
                    if (_application.Connections.Contains(hostPort))
                    {
                        client = _application.Connections[hostPort];
                    }
                    else
                    {
                        client = _application.AddConnection(host, port, "default", password);
                    }

                    if (client == null)
                    {
                        UpdateStatus("ErrorBrush", "Failed to create connection");
                        return;
                    }

                    var entry = EnsureServerEntry(hostPort);
                    WireClientEvents(client, entry);
                    _selectedServer = entry;
                    entry.State = ServerConnectionState.Connecting;
                    client.AutomaticallyConnect = true;

                    LoadServerView(entry);
                    UpdateSidebarButtons();
                    UpdateContentVisibility();
                    UpdateConnectionCount();
                    SwitchTab(6);

                    _application.SaveMainConfig();
                }
            }
            catch (System.Exception ex)
            {
                UpdateStatus("ErrorBrush", $"Error: {ex.Message}");
            }
        }

        private void OnSidebarServerClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is ServerEntry entry)
            {
                _selectedServer = entry;
                LoadServerView(entry);
                UpdateSidebarButtons();
                UpdateContentVisibility();

                var client = GetClient(entry.HostPort);
                if (client?.Game != null && client.Game.IsLoggedIn)
                {
                    client.Game.SendAdminListPlayersPacket(new CPlayerSubset(CPlayerSubset.PlayerSubsetType.All));
                    client.Game.SendServerinfoPacket();
                }

                if (entry.IsConnected || entry.State == ServerConnectionState.Connecting)
                    SwitchTab(6);
            }
        }

        private void OnContextConnect(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem mi && mi.DataContext is ServerEntry entry)
            {
                var client = GetClient(entry.HostPort);
                if (client != null)
                {
                    client.AutomaticallyConnect = true;
                    client.Connect();
                }
            }
        }

        private void OnContextDisconnect(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem mi && mi.DataContext is ServerEntry entry)
            {
                var client = GetClient(entry.HostPort);
                if (client != null)
                {
                    client.AutomaticallyConnect = false;
                    client.Shutdown();
                }
                entry.State = ServerConnectionState.Disconnected;
                entry.ConsoleLogger?.Dispose();
                entry.ConsoleLogger = null;
                UpdateSidebarButtons();
            }
        }

        private async void OnContextSetNickname(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem mi || mi.DataContext is not ServerEntry entry) return;

            var dialog = new Avalonia.Controls.Window
            {
                Title = Loc.T("dialog.nickname.title", "Set Nickname"),
                Width = 320,
                Height = 160,
                WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterOwner,
                CanResize = false
            };

            string result = null;
            var panel = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 12 };
            panel.Children.Add(new TextBlock { Text = Loc.T("dialog.nickname.prompt", "Sidebar nickname (max 5 chars):"), FontSize = 13 });
            var input = new TextBox
            {
                Text = entry.Nickname ?? "",
                MaxLength = 5,
                Watermark = "e.g. EZ#1",
                FontSize = 14
            };
            panel.Children.Add(input);
            var btnPanel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
            var clearBtn = new Button { Content = Loc.T("dialog.nickname.clear", "Clear"), Padding = new Avalonia.Thickness(12, 6) };
            clearBtn.Click += (s, a) => { result = ""; dialog.Close(); };
            var cancelBtn = new Button { Content = Loc.T("dialog.cancel", "Cancel"), Padding = new Avalonia.Thickness(12, 6) };
            cancelBtn.Click += (s, a) => dialog.Close();
            var okBtn = new Button { Content = Loc.T("dialog.ok", "OK"), Padding = new Avalonia.Thickness(16, 6) };
            okBtn.Click += (s, a) => { result = input.Text; dialog.Close(); };
            btnPanel.Children.Add(clearBtn);
            btnPanel.Children.Add(cancelBtn);
            btnPanel.Children.Add(okBtn);
            panel.Children.Add(btnPanel);
            dialog.Content = panel;

            await dialog.ShowDialog(this);
            if (result == null) return; // cancelled

            entry.Nickname = string.IsNullOrWhiteSpace(result) ? null : result.Trim();

            // Persist to client and config
            var client = GetClient(entry.HostPort);
            if (client != null)
            {
                client.Nickname = entry.Nickname ?? "";
                _application.SaveMainConfig();
            }
        }

        private async void OnContextCopyServerInfo(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem mi || mi.DataContext is not ServerEntry entry) return;

            var info = new Newtonsoft.Json.Linq.JObject
            {
                ["host"] = entry.HostPort?.Split(':').FirstOrDefault() ?? "",
                ["port"] = ushort.TryParse(entry.HostPort?.Split(':').LastOrDefault(), out var p) ? p : 0,
                ["name"] = entry.ServerName ?? "",
                ["gameType"] = entry.GameType ?? "",
                ["nickname"] = entry.Nickname ?? "",
                ["isLayer"] = entry.IsLayerConnection,
            };

            var json = info.ToString(Newtonsoft.Json.Formatting.Indented);
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null)
                await clipboard.SetTextAsync(json);

            UpdateStatus("SuccessBrush", Loc.T("status.copied", "Server info copied to clipboard"));
        }

        private async void OnImportServers(object sender, RoutedEventArgs e)
        {
            // Step 1: Paste JSON dialog
            var pasteDialog = new Avalonia.Controls.Window
            {
                Title = Loc.T("dialog.import.title", "Import Servers"),
                Width = 500,
                Height = 400,
                WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterOwner,
                CanResize = false
            };

            string pastedJson = null;
            var pastePanel = new StackPanel { Margin = new Avalonia.Thickness(16), Spacing = 10 };
            pastePanel.Children.Add(new TextBlock
            {
                Text = Loc.T("dialog.import.prompt", "Paste server JSON (single object or array):"),
                FontSize = 13,
                FontWeight = Avalonia.Media.FontWeight.SemiBold
            });
            var jsonInput = new TextBox
            {
                AcceptsReturn = true,
                Height = 260,
                FontFamily = new Avalonia.Media.FontFamily("Consolas,Courier New,monospace"),
                FontSize = 12,
                Watermark = "{\n  \"host\": \"1.2.3.4\",\n  \"port\": 47200,\n  \"name\": \"My Server\"\n}"
            };
            pastePanel.Children.Add(jsonInput);
            var pasteBtnPanel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
            var pasteCancelBtn = new Button { Content = Loc.T("dialog.cancel", "Cancel"), Padding = new Avalonia.Thickness(16, 6) };
            pasteCancelBtn.Click += (s, a) => pasteDialog.Close();
            var pasteOkBtn = new Button { Content = Loc.T("dialog.import.button", "Import"), Padding = new Avalonia.Thickness(16, 6) };
            pasteOkBtn.Click += (s, a) => { pastedJson = jsonInput.Text; pasteDialog.Close(); };
            pasteBtnPanel.Children.Add(pasteCancelBtn);
            pasteBtnPanel.Children.Add(pasteOkBtn);
            pastePanel.Children.Add(pasteBtnPanel);
            pasteDialog.Content = pastePanel;

            await pasteDialog.ShowDialog(this);
            if (string.IsNullOrWhiteSpace(pastedJson)) return;

            // Step 2: Parse JSON — accept single object or array
            List<Newtonsoft.Json.Linq.JObject> servers;
            try
            {
                var token = Newtonsoft.Json.Linq.JToken.Parse(pastedJson);
                if (token is Newtonsoft.Json.Linq.JArray arr)
                    servers = arr.OfType<Newtonsoft.Json.Linq.JObject>().ToList();
                else if (token is Newtonsoft.Json.Linq.JObject obj)
                    servers = new List<Newtonsoft.Json.Linq.JObject> { obj };
                else
                {
                    UpdateStatus("ErrorBrush", Loc.T("dialog.import.invalidjson", "Invalid JSON format"));
                    return;
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("ErrorBrush", Loc.TF("dialog.import.parseerror", "JSON parse error: {0}", ex.Message));
                return;
            }

            if (servers.Count == 0)
            {
                UpdateStatus("WarningBrush", Loc.T("dialog.import.noservers", "No servers imported"));
                return;
            }

            // Step 3: Wizard — prompt for credentials per server
            int imported = 0;
            foreach (var srv in servers)
            {
                string host = srv["host"]?.ToString() ?? "";
                int rawPort = srv["port"]?.ToObject<int>() ?? 47200;
                ushort port = (rawPort > 0 && rawPort <= 65535) ? (ushort)rawPort : (ushort)47200;
                string name = srv["name"]?.ToString() ?? "";
                string gameType = srv["gameType"]?.ToString() ?? "";
                string nickname = srv["nickname"]?.ToString() ?? "";
                bool isLayer = srv["isLayer"]?.ToObject<bool>() ?? false;

                if (string.IsNullOrEmpty(host)) continue;

                string hostPort = $"{host}:{port}";
                if (_application.Connections.Contains(hostPort))
                    continue; // skip duplicates

                // Credential prompt
                var credDialog = new Avalonia.Controls.Window
                {
                    Title = Loc.TF("dialog.import.credentials", "Credentials: {0}", name ?? hostPort),
                    Width = 380,
                    Height = isLayer ? 220 : 180,
                    WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterOwner,
                    CanResize = false
                };

                string enteredPassword = null;
                string enteredUsername = null;
                bool credConfirmed = false;

                var credPanel = new StackPanel { Margin = new Avalonia.Thickness(16), Spacing = 10 };
                credPanel.Children.Add(new TextBlock
                {
                    Text = $"Server {imported + 1}/{servers.Count}: {(string.IsNullOrEmpty(name) ? hostPort : name)}",
                    FontSize = 13,
                    FontWeight = Avalonia.Media.FontWeight.SemiBold
                });
                credPanel.Children.Add(new TextBlock { Text = hostPort, FontSize = 11, Foreground = Avalonia.Media.Brushes.Gray });

                TextBox usernameInput = null;
                if (isLayer)
                {
                    usernameInput = new TextBox { Watermark = Loc.T("dialog.import.username", "Username"), FontSize = 13 };
                    credPanel.Children.Add(usernameInput);
                }

                var passwordInput = new TextBox
                {
                    PasswordChar = '\u2022',
                    Watermark = isLayer ? Loc.T("dialog.import.password.layer", "Password") : Loc.T("dialog.import.password", "RCON Password"),
                    FontSize = 13
                };
                credPanel.Children.Add(passwordInput);

                var credBtnPanel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
                var skipBtn = new Button { Content = Loc.T("dialog.import.skip", "Skip"), Padding = new Avalonia.Thickness(12, 6) };
                skipBtn.Click += (s, a) => credDialog.Close();
                var addBtn = new Button { Content = Loc.T("dialog.import.addserver", "Add Server"), Padding = new Avalonia.Thickness(16, 6) };
                addBtn.Click += (s, a) =>
                {
                    enteredPassword = passwordInput.Text ?? "";
                    enteredUsername = usernameInput?.Text ?? "";
                    credConfirmed = true;
                    credDialog.Close();
                };
                credBtnPanel.Children.Add(skipBtn);
                credBtnPanel.Children.Add(addBtn);
                credPanel.Children.Add(credBtnPanel);
                credDialog.Content = credPanel;

                await credDialog.ShowDialog(this);
                if (!credConfirmed) continue;

                // Add the server
                string username = isLayer ? enteredUsername : "";
                var connection = _application.AddConnection(host, port, username, enteredPassword);
                if (connection != null)
                {
                    if (!string.IsNullOrEmpty(name))
                        connection.ConnectionServerName = name;
                    if (!string.IsNullOrEmpty(gameType))
                        connection.CachedGameType = gameType;
                    if (!string.IsNullOrEmpty(nickname))
                        connection.Nickname = nickname;

                    connection.AutomaticallyConnect = true;

                    var entry = EnsureServerEntry(hostPort);
                    WireClientEvents(connection, entry);

                    if (!string.IsNullOrEmpty(name))
                        entry.ServerName = name;
                    if (!string.IsNullOrEmpty(gameType))
                        entry.GameType = gameType;
                    if (!string.IsNullOrEmpty(nickname))
                        entry.Nickname = nickname;
                    if (isLayer)
                    {
                        entry.IsLayerConnection = true;
                        entry.LayerUsername = enteredUsername;
                    }

                    imported++;
                }
            }

            if (imported > 0)
            {
                _application.SaveMainConfig();
                SortAndGroupServers();
                UpdateConnectionCount();
                UpdateStatus("SuccessBrush", Loc.TF("dialog.import.success", "Imported {0} server(s)", imported));
            }
            else
            {
                UpdateStatus("WarningBrush", Loc.T("dialog.import.noservers", "No servers imported"));
            }
        }

        private void OnContextEdit(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem mi && mi.DataContext is ServerEntry entry)
            {
                _selectedServer = entry;
                OnEditServer(sender, e);
            }
        }

        private void OnConnectSelected(object sender, RoutedEventArgs e)
        {
            ConnectSelectedServer();
        }

        private void ConnectSelectedServer()
        {
            if (_selectedServer == null) return;
            var client = GetClient(_selectedServer.HostPort);
            if (client == null) return;

            _selectedServer.State = ServerConnectionState.Connecting;
            UpdateStatus("WarningBrush", $"Connecting to {_selectedServer.HostPort}...");
            client.AutomaticallyConnect = true;
            client.Connect();
            UpdateSidebarButtons();
            UpdateContentVisibility();
        }

        private void OnDisconnect(object sender, RoutedEventArgs e)
        {
            if (_selectedServer == null) return;
            var client = GetClient(_selectedServer.HostPort);
            if (client == null) return;

            client.AutomaticallyConnect = false;
            client.Shutdown();
            _selectedServer.State = ServerConnectionState.Disconnected;
            _selectedServer.ConsoleLogger?.Dispose();
            _selectedServer.ConsoleLogger = null;
            _wiredConsoles.Remove(_selectedServer.HostPort);

            UpdateStatus("ErrorBrush", "Disconnected");
            UpdateSidebarButtons();
            UpdateContentVisibility();
        }

        private void OnToggleAutoConnect(object sender, RoutedEventArgs e)
        {
            if (_selectedServer == null) return;
            var client = GetClient(_selectedServer.HostPort);
            if (client == null) return;

            client.AutomaticallyConnect = !client.AutomaticallyConnect;
            UpdateSidebarButtons();
            _application.SaveMainConfig();
        }

        private async void OnRemoveServer(object sender, RoutedEventArgs e)
        {
            if (_selectedServer == null) return;
            await RemoveServerEntry(_selectedServer);
        }

        private async void OnContextRemoveServer(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem mi && mi.DataContext is ServerEntry entry)
            {
                await RemoveServerEntry(entry);
            }
        }

        private async System.Threading.Tasks.Task RemoveServerEntry(ServerEntry entry)
        {
            // Confirmation dialog
            var dialog = new Avalonia.Controls.Window
            {
                Title = Loc.T("dialog.remove.title", "Confirm Remove"),
                Width = 350,
                Height = 150,
                WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterOwner,
                CanResize = false
            };
            bool confirmed = false;
            var panel = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 16 };
            panel.Children.Add(new TextBlock { Text = Loc.TF("dialog.remove.message", "Remove server {0}?", entry.DisplayLabel), TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            var btnPanel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
            var cancelBtn = new Button { Content = Loc.T("dialog.cancel", "Cancel"), Padding = new Avalonia.Thickness(16, 6) };
            cancelBtn.Click += (s, a) => dialog.Close();
            var removeBtn = new Button { Content = Loc.T("dialog.remove.button", "Remove"), Padding = new Avalonia.Thickness(16, 6) };
            removeBtn.Click += (s, a) => { confirmed = true; dialog.Close(); };
            btnPanel.Children.Add(cancelBtn);
            btnPanel.Children.Add(removeBtn);
            panel.Children.Add(btnPanel);
            dialog.Content = panel;

            await dialog.ShowDialog(this);
            if (!confirmed) return;

            var client = GetClient(entry.HostPort);

            if (client != null)
            {
                client.AutomaticallyConnect = false;
                client.Shutdown();
                _application.Connections.Remove(entry.HostPort);
                _wiredClients.Remove(entry.HostPort);
            }

            _wiredGameEntries.Remove(entry);
            _wiredConsoles.Remove(entry.HostPort);
            _healthTrackers.Remove(entry.HostPort);
            if (_retryTokens.TryGetValue(entry.HostPort, out var retryCts))
            {
                retryCts.Cancel();
                retryCts.Dispose();
                _retryTokens.Remove(entry.HostPort);
            }
            entry.ConsoleLogger?.Dispose();
            entry.ConsoleLogger = null;
            _servers.Remove(entry);
            _serverLookup.Remove(entry.HostPort);

            // If the removed server was currently selected, clear the view
            if (_selectedServer == entry)
            {
                _selectedServer = null;
                UpdateStatus("TextSecondaryBrush", Loc.T("status.serverremoved", "Server removed"));
                ShowConnectButton(false);
                ShowDisconnectButton(false);
                ShowRemoveButton(false);
                ShowEditButton(false);
                ClearServerContext();
                UpdateContentVisibility();
            }

            UpdateConnectionCount();
            _application.SaveMainConfig();
        }

        // --- Load Server View (switch main panel to selected server's data) ---

        private void ClearServerContext()
        {
            // Clear all panels so stale data from previous server doesn't show
            _mapListPanel?.SetClient(null);
            _banListPanel?.SetClient(null);
            _reservedSlotsPanel?.SetClient(null);
            _pluginsPanel?.SetClient(null);
            _accountsPanel?.SetClient(null);
            _eventsPanel?.SetClient(null);
            _serverSettingsPanel?.SetClient(null);
            _playerActionsPanel?.SetClient(null);
            _layerPanel?.SetClient(null);
            _spectatorListPanel?.SetClient(null);
            _punkBusterPanel?.SetClient(null);
            _textChatModerationPanel?.SetClient(null);

            if (_chatLog != null) _chatLog.Text = "";

            if (_consoleLogList != null)
                _consoleLogList.ItemsSource = new List<string>();

            if (_killFeedList != null)
                _killFeedList.ItemsSource = new List<string>();

            // Clear team panels
            for (int t = 0; t < 4; t++)
            {
                if (_teamLists[t] != null)
                    _teamLists[t].ItemsSource = new List<object>();
                if (_teamHeaders[t] != null) _teamHeaders[t].Text = $"Team {t + 1} (0)";
            }

            // Clear spectator/commander panels
            if (_spectatorList != null)
                _spectatorList.ItemsSource = new List<PlayerDisplayInfo>();
            if (_spectatorHeader != null) _spectatorHeader.Text = "Spectators (0)";
            if (_spectatorPanel != null) _spectatorPanel.IsVisible = false;
            if (_commanderList != null)
                _commanderList.ItemsSource = new List<PlayerDisplayInfo>();
            if (_commanderHeader != null) _commanderHeader.Text = "Commanders (0)";
            if (_commanderPanel != null) _commanderPanel.IsVisible = false;

            // Clear dashboard
            if (_playerGraphCanvas != null) _playerGraphCanvas.Children.Clear();

            TextBlock[] dashFields = { _dashServerName, _dashGameType, _dashServerVersion,
                _dashMapMode, _dashPlayerCount, _dashRound, _dashUptime,
                _dashRoundTime, _dashRegion, _dashTeamScores[0], _dashTeamScores[1],
                _dashConnectionInfo, _dashGraphRange };
            foreach (var tb in dashFields)
            {
                if (tb != null) tb.Text = "--";
            }
        }

        private void LoadServerView(ServerEntry entry)
        {
            ClearServerContext();

            var client = GetClient(entry.HostPort);
            bool connected = entry.IsConnected && client?.Game != null;

            // Update all panels with the selected server's client
            _mapListPanel?.SetClient(client);
            _banListPanel?.SetClient(client);
            _reservedSlotsPanel?.SetClient(client);
            _pluginsPanel?.SetClient(client);
            _accountsPanel?.SetClient(client);
            _accountsPanel?.SetApplication(_application);
            _eventsPanel?.SetClient(client);
            _serverSettingsPanel?.SetClient(client);
            _playerActionsPanel?.SetClient(client);
            _layerPanel?.SetClient(client);
            _spectatorListPanel?.SetClient(client);
            _punkBusterPanel?.SetClient(client);
            _textChatModerationPanel?.SetClient(client);
            _optionsPanel?.SetApplication(_application);

            // Load data for connected servers
            if (connected)
            {
                _mapListPanel?.LoadData();
                _banListPanel?.LoadData();
                _reservedSlotsPanel?.LoadData();
                _textChatModerationPanel?.LoadData();
            }

            // Status
            if (connected)
                UpdateStatus("SuccessBrush", entry.ServerName ?? entry.HostPort);
            else
                UpdateStatus("TextSecondaryBrush", entry.HostPort);

            // Server info panel (on connection tab)
            if (connected && entry.LastServerInfo != null)
            {
                var info = entry.LastServerInfo;
                UpdateServerInfoPanel(entry.ServerName ?? entry.HostPort,
                    $"{info.Map ?? "?"} — {info.GameMode ?? "?"} — {info.PlayerCount}/{info.MaxPlayerCount} players");
            }
            else if (connected)
            {
                UpdateServerInfoPanel($"Connected: {entry.HostPort}", "Waiting for server info...");
            }
            else
            {
                UpdateServerInfoPanel("", "");
            }

            // Chat
            entry.ChatText.Clear();
            entry.ChatText.AppendJoin('\n', entry.ChatLines);
            if (_chatLog != null) _chatLog.Text = entry.ChatText.ToString();

            // Players
            UpdateTeamPanels(entry);

            // Server Info dashboard
            var dashClient = GetClient(entry.HostPort);
            if (dashClient?.Game != null)
                UpdateDashboard(entry, dashClient.Game);

            // Kill feed
            if (_killFeedList != null) _killFeedList.ItemsSource = entry.KillFeed;

            // Console
            if (_consoleLogList != null)
            {
                _consoleLogList.ItemsSource = entry.ConsoleLines;
                // Scroll to bottom after loading
                Dispatcher.UIThread.Post(() =>
                {
                    try
                    {
                        if (_consoleLogList.ItemCount > 0)
                            _consoleLogList.ScrollIntoView(_consoleLogList.ItemCount - 1);
                    }
                    catch { }
                }, Avalonia.Threading.DispatcherPriority.Background);
            }
        }

        // --- Chat ---

        private void AppendChat(ServerEntry entry, string line)
        {
            string timestamp = DateTime.Now.ToString("HH:mm:ss");
            string fullLine = $"[{timestamp}] {line}";
            entry.ChatLines.Enqueue(fullLine);

            while (entry.ChatLines.Count > ServerEntry.MaxChatLines)
            {
                entry.ChatLines.TryDequeue(out _);
            }

            if (_selectedServer == entry)
            {
                if (_chatLog != null)
                {
                    if (entry.ChatText.Length > 0)
                        entry.ChatText.AppendLine();
                    entry.ChatText.Append(fullLine);

                    // Rebuild from queue when at capacity to stay in sync
                    if (entry.ChatLines.Count >= ServerEntry.MaxChatLines)
                    {
                        entry.ChatText.Clear();
                        entry.ChatText.AppendJoin('\n', entry.ChatLines);
                    }

                    _chatLog.Text = entry.ChatText.ToString();
                }
                _chatScroller?.ScrollToEnd();
            }
        }

        private void OnSendChat(object sender, RoutedEventArgs e)
        {
            var client = SelectedClient;
            if (_chatInput == null || string.IsNullOrWhiteSpace(_chatInput.Text) || client?.Game == null || _selectedServer == null)
                return;

            string msg = _chatInput.Text;
            string chatName = _selectedServer.IsLayerConnection && !string.IsNullOrEmpty(_selectedServer.LayerUsername)
                ? _selectedServer.LayerUsername : "Admin";
            client.Game.SendAdminSayPacket(msg, new CPlayerSubset(CPlayerSubset.PlayerSubsetType.All));
            AppendChat(_selectedServer, $"[{chatName}] {msg}");
            _chatInput.Text = "";
        }

        private void OnChatInputKeyDown(object sender, Avalonia.Input.KeyEventArgs e)
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                OnSendChat(sender, e);
                e.Handled = true;
            }
        }

        // --- Console ---

        private void OnConsoleInputKeyDown(object sender, Avalonia.Input.KeyEventArgs e)
        {
            var consoleInput = sender as TextBox;
            if (consoleInput == null) return;

            if (e.Key == Avalonia.Input.Key.Enter)
            {
                if (_consoleSuggestions != null) _consoleSuggestions.IsVisible = false;
                OnSendConsoleCommand(sender, e);
                e.Handled = true;
            }
            else if (e.Key == Avalonia.Input.Key.Up)
            {
                // Navigate command history (older)
                if (_commandHistory.Count > 0)
                {
                    if (_historyIndex < _commandHistory.Count - 1)
                        _historyIndex++;
                    consoleInput.Text = _commandHistory[_commandHistory.Count - 1 - _historyIndex];
                    consoleInput.CaretIndex = consoleInput.Text?.Length ?? 0;
                }
                e.Handled = true;
            }
            else if (e.Key == Avalonia.Input.Key.Down)
            {
                // Navigate command history (newer)
                if (_historyIndex > 0)
                {
                    _historyIndex--;
                    consoleInput.Text = _commandHistory[_commandHistory.Count - 1 - _historyIndex];
                    consoleInput.CaretIndex = consoleInput.Text?.Length ?? 0;
                }
                else
                {
                    _historyIndex = -1;
                    consoleInput.Text = "";
                }
                e.Handled = true;
            }
            else if (e.Key == Avalonia.Input.Key.Tab)
            {
                // Auto-complete: pick suggestion or complete common prefix
                if (_consoleSuggestions != null && _consoleSuggestions.IsVisible && _consoleSuggestions.ItemCount > 0)
                {
                    string selected = (_consoleSuggestions.SelectedItem ?? _consoleSuggestions.Items.Cast<object>().First())?.ToString();
                    if (selected != null)
                    {
                        string cmdName = selected.Split(' ')[0];
                        consoleInput.Text = cmdName + " ";
                        consoleInput.CaretIndex = consoleInput.Text.Length;
                        _consoleSuggestions.IsVisible = false;
                    }
                }
                else
                {
                    string text = consoleInput.Text ?? "";
                    string prefix = text.Split(' ')[0];
                    var matches = new List<RconCommandDef>();
                    foreach (var cmd in RconCommandDatabase.Commands)
                    {
                        if (cmd.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && IsCommandForCurrentGame(cmd))
                            matches.Add(cmd);
                    }
                    if (matches.Count == 1)
                    {
                        consoleInput.Text = matches[0].Name + " ";
                        consoleInput.CaretIndex = consoleInput.Text.Length;
                    }
                }
                e.Handled = true;
            }
            else if (e.Key == Avalonia.Input.Key.Escape)
            {
                if (_consoleSuggestions != null) _consoleSuggestions.IsVisible = false;
                e.Handled = true;
            }
        }

        private void OnSendConsoleCommand(object sender, RoutedEventArgs e)
        {
            var client = SelectedClient;
            if (_consoleInput == null || string.IsNullOrWhiteSpace(_consoleInput.Text) || client?.Game == null || _selectedServer == null)
                return;

            string cmd = _consoleInput.Text.Trim();
            var words = new List<string>(cmd.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            if (words.Count == 0) return;

            // Validate command
            string cmdName = words[0];
            int paramCount = words.Count - 1;

            if (RconCommandDatabase.Lookup.TryGetValue(cmdName, out var cmdDef))
            {
                if (paramCount < cmdDef.MinParams)
                {
                    string timestamp2 = DateTime.Now.ToString("HH:mm:ss");
                    _selectedServer.ConsoleLines.Add(new ConsoleLine
                    {
                        Text = $"[{timestamp2}] Error: Too few parameters. Usage: {cmdDef.Signature}",
                        RawText = $"Error: Too few parameters for {cmdName}",
                        ColorBrush = ThemeBrush("ErrorBrush") as IBrush ?? Brushes.Red,
                        Weight = Avalonia.Media.FontWeight.Bold
                    });
                    if (_consoleLogList != null && _consoleLogList.ItemCount > 0)
                        _consoleLogList.ScrollIntoView(_consoleLogList.ItemCount - 1);
                    return;
                }
                if (cmdDef.MaxParams >= 0 && paramCount > cmdDef.MaxParams)
                {
                    string timestamp2 = DateTime.Now.ToString("HH:mm:ss");
                    _selectedServer.ConsoleLines.Add(new ConsoleLine
                    {
                        Text = $"[{timestamp2}] Error: Too many parameters. Usage: {cmdDef.Signature}",
                        RawText = $"Error: Too many parameters for {cmdName}",
                        ColorBrush = ThemeBrush("ErrorBrush") as IBrush ?? Brushes.Red,
                        Weight = Avalonia.Media.FontWeight.Bold
                    });
                    if (_consoleLogList != null && _consoleLogList.ItemCount > 0)
                        _consoleLogList.ScrollIntoView(_consoleLogList.ItemCount - 1);
                    return;
                }
            }

            // Add to command history
            if (_commandHistory.Count == 0 || _commandHistory[_commandHistory.Count - 1] != cmd)
                _commandHistory.Add(cmd);
            _historyIndex = -1;

            string timestamp = DateTime.Now.ToString("HH:mm:ss");
            var line = new ConsoleLine
            {
                Text = $"[{timestamp}] > {cmd}",
                RawText = cmd,
                ColorBrush = ThemeBrush("WarningBrush") as IBrush ?? Brushes.Orange,
                Weight = Avalonia.Media.FontWeight.Bold
            };
            _selectedServer.ConsoleLines.Add(line);
            _selectedServer.ConsoleLogger?.WriteLine(line.Text);
            _consoleInput.Text = "";

            if (_consoleLogList != null && _consoleLogList.ItemCount > 0)
                _consoleLogList.ScrollIntoView(_consoleLogList.ItemCount - 1);

            client.SendRequest(words);
        }

        private void OnConsoleInputTextChanged(object sender, Avalonia.Controls.TextChangedEventArgs e)
        {
            var consoleInput = sender as TextBox;
            if (consoleInput == null || _consoleSuggestions == null) return;

            string text = consoleInput.Text ?? "";
            string prefix = text.Split(' ')[0];

            if (prefix.Length >= 2)
            {
                var matches = new List<string>();
                foreach (var cmd in RconCommandDatabase.Commands)
                {
                    if (cmd.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && IsCommandForCurrentGame(cmd))
                        matches.Add(cmd.Signature);
                }

                if (matches.Count > 0 && matches.Count <= 20)
                {
                    _consoleSuggestions.ItemsSource = matches;
                    _consoleSuggestions.IsVisible = true;
                }
                else
                {
                    _consoleSuggestions.IsVisible = false;
                }
            }
            else
            {
                _consoleSuggestions.IsVisible = false;
            }
        }

        private void OnSuggestionSelected(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            var suggestionsBox = sender as ListBox;
            if (suggestionsBox?.SelectedItem == null || _consoleInput == null) return;

            // Extract just the command name from the signature
            string selected = suggestionsBox.SelectedItem.ToString();
            string cmdName = selected.Split(' ')[0];
            _consoleInput.Text = cmdName + " ";
            _consoleInput.CaretIndex = _consoleInput.Text.Length;
            suggestionsBox.IsVisible = false;
            _consoleInput.Focus();
        }

        private void OnCopyConsoleSelected(object sender, RoutedEventArgs e)
        {
            if (_consoleLogList?.SelectedItems == null) return;
            var sb = new StringBuilder();
            foreach (var item in _consoleLogList.SelectedItems)
                if (item is ConsoleLine line) sb.AppendLine(line.Text);
            if (sb.Length > 0)
                TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(sb.ToString());
        }

        private void OnCopyConsoleAll(object sender, RoutedEventArgs e)
        {
            if (_selectedServer == null) return;
            var sb = new StringBuilder();
            foreach (var line in _selectedServer.ConsoleLines)
                sb.AppendLine(line.Text);
            if (sb.Length > 0)
                TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(sb.ToString());
        }

        private void OnClearConsole(object sender, RoutedEventArgs e)
        {
            if (_selectedServer == null) return;
            _selectedServer.ConsoleLines.Clear();
        }

        // --- UI Helpers ---

        private void OnThemeToggle(object sender, RoutedEventArgs e) => App.ThemeManager.ToggleTheme();

        private void OnToggleTheme(object sender, RoutedEventArgs e) => OnThemeToggle(sender, e);

        private async void OnOpenSettings(object sender, RoutedEventArgs e)
        {
            _optionsPanel.SetApplication(_application);
            var dialog = new SettingsDialog();
            dialog.SetContent(_optionsPanel);
            await dialog.ShowDialog(this);
        }

        private void OnOpenOptions(object sender, RoutedEventArgs e) => OnOpenSettings(sender, e);

        private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void OnMaximizeClick(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

        private void OnTitleBarPointerPressed(object sender, Avalonia.Input.PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                if (e.ClickCount == 2)
                {
                    // Double-click to maximize/restore
                    WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                }
                else
                {
                    BeginMoveDrag(e);
                }
            }
        }

        private void OnDashboardClick(object sender, RoutedEventArgs e) => OnGoHome(sender, e);

        /// <summary>
        /// Apply localized strings to all UI elements that have hardcoded text.
        /// Called after CacheControls and whenever the language changes.
        /// </summary>
        private void OnLanguageSwitched()
        {
            ApplyLocalization();
            _mapListPanel?.ApplyLocalization();
            _banListPanel?.ApplyLocalization();
            _serverSettingsPanel?.ApplyLocalization();
            _accountsPanel?.ApplyLocalization();
            _eventsPanel?.ApplyLocalization();
            _pluginsPanel?.ApplyLocalization();
            _layerPanel?.ApplyLocalization();
            _playerActionsPanel?.ApplyLocalization();
            _reservedSlotsPanel?.ApplyLocalization();
            _spectatorListPanel?.ApplyLocalization();
            _punkBusterPanel?.ApplyLocalization();
            _textChatModerationPanel?.ApplyLocalization();
        }

        private void ApplyLocalization()
        {
            // Nav buttons — map Tag to loc key
            var navKeys = new Dictionary<string, string>
            {
                { "6", "nav.info" }, { "1", "nav.chat" }, { "2", "nav.players" },
                { "3", "nav.maps" }, { "4", "nav.bans" }, { "5", "nav.reserved" },
                { "14", "nav.spectators" }, { "15", "nav.punkbuster" }, { "16", "nav.chatmod" },
                { "7", "nav.settings" }, { "8", "nav.plugins" }, { "9", "nav.accounts" },
                { "10", "nav.events" }, { "11", "nav.console" }, { "12", "nav.layer" },
            };

            if (_tabBar != null)
            {
                foreach (var child in _tabBar.Children)
                {
                    if (child is Button btn && btn.Tag is string tag && navKeys.TryGetValue(tag, out var locKey))
                    {
                        btn.Content = Services.Loc.T(locKey);
                    }
                }
            }

            // Sidebar action buttons
            if (_connectSelectedButton != null)
                _connectSelectedButton.Content = Services.Loc.T("action.connect", "CONNECT");
            if (_disconnectButton != null)
                _disconnectButton.Content = Services.Loc.T("action.disconnect", "DISCONNECT");
            if (_editServerButton != null)
                _editServerButton.Content = Services.Loc.T("action.edit", "EDIT");
            if (_removeServerButton != null)
                _removeServerButton.Content = Services.Loc.T("action.remove", "REMOVE");

            // Import servers context menu item (directly named, not in DataTemplate)
            if (_ctxImportServers != null)
                _ctxImportServers.Header = Services.Loc.T("action.importservers", "Import Servers (JSON)");

            // Landing page static labels
            if (_landingSubtitle != null)
                _landingSubtitle.Text = Services.Loc.T("landing.subtitle", "FROSTBITE RCON ADMINISTRATION");
            if (_landingServersLabel != null)
                _landingServersLabel.Text = Services.Loc.T("landing.servers", "SERVERS");
            if (_landingOnlineLabel != null)
                _landingOnlineLabel.Text = Services.Loc.T("landing.online", "ONLINE");
            if (_landingPlayersLabel != null)
                _landingPlayersLabel.Text = Services.Loc.T("landing.players", "PLAYERS");
            if (_landingAddServerButton != null)
                _landingAddServerButton.Content = Services.Loc.T("landing.addserver", "+ ADD SERVER");

            // Player column headers — rebuild template with localized strings
            RebuildPlayerColumnHeaderTemplate();
        }

        private void RebuildPlayerColumnHeaderTemplate()
        {
            string colPlayer = Services.Loc.T("player.col.player", "Player");
            string colScore = Services.Loc.T("player.col.score", "Score");
            string colKills = Services.Loc.T("player.col.kills", "K");
            string colDeaths = Services.Loc.T("player.col.deaths", "D");
            string colPing = Services.Loc.T("player.col.ping", "Ping");
            string colSquad = Services.Loc.T("player.col.squad", "Squad");
            string colThreat = Services.Loc.T("player.col.threat", "Threat");

            if (_colHeaderPresenters == null)
                return;

            foreach (var presenter in _colHeaderPresenters)
            {
                if (presenter?.Child is Grid grid && grid.Children.Count >= 7)
                {
                    if (grid.Children[0] is TextBlock tbPlayer) tbPlayer.Text = colPlayer;
                    if (grid.Children[1] is TextBlock tbScore) tbScore.Text = colScore;
                    if (grid.Children[2] is TextBlock tbKills) tbKills.Text = colKills;
                    if (grid.Children[3] is TextBlock tbDeaths) tbDeaths.Text = colDeaths;
                    if (grid.Children[4] is TextBlock tbPing) tbPing.Text = colPing;
                    if (grid.Children[5] is TextBlock tbSquad) tbSquad.Text = colSquad;
                    if (grid.Children[6] is TextBlock tbThreat) tbThreat.Text = colThreat;
                }
            }
        }

        private void OnServerContextMenuOpening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (sender is not ContextMenu menu) return;
            var items = menu.Items.OfType<MenuItem>().ToList();
            if (items.Count < 6) return;
            items[0].Header = Services.Loc.T("context.connect", "Connect");
            items[1].Header = Services.Loc.T("context.disconnect", "Disconnect");
            items[2].Header = Services.Loc.T("context.setnickname", "Set Nickname");
            items[3].Header = Services.Loc.T("context.copyserverinfo", "Copy Server Info");
            items[4].Header = Services.Loc.T("context.editserver", "Edit Server");
            items[5].Header = Services.Loc.T("context.removeserver", "Remove Server");
        }

        private void OnPlayerContextMenuOpening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (sender is not ContextMenu menu) return;
            var items = menu.Items.OfType<MenuItem>().ToList();
            if (items.Count < 9) return;
            items[0].Header = Services.Loc.T("context.kill", "Kill");
            items[1].Header = Services.Loc.T("context.kick", "Kick...");
            items[2].Header = Services.Loc.TF("context.moveteam", "Move to Team {0}", 1);
            items[3].Header = Services.Loc.TF("context.moveteam", "Move to Team {0}", 2);
            items[4].Header = Services.Loc.TF("context.moveteam", "Move to Team {0}", 3);
            items[5].Header = Services.Loc.TF("context.moveteam", "Move to Team {0}", 4);
            items[6].Header = Services.Loc.T("context.ban", "Ban (Name)...");
            items[7].Header = Services.Loc.T("context.copyname", "Copy Name");
            items[8].Header = Services.Loc.T("context.copyguid", "Copy EAGUID");
        }

        /// <summary>Static brush resolver for use in static methods.</summary>
        private static IBrush ResolveThemeBrush(string resourceKey)
        {
            try
            {
                var app = Avalonia.Application.Current;
                if (app != null && app.TryGetResource(resourceKey, app.ActualThemeVariant, out var val) && val is IBrush b)
                    return b;
            }
            catch { }
            return null;
        }

        /// <summary>Resolve a brush from the current theme's resource dictionary.</summary>
        private IBrush ThemeBrush(string resourceKey)
        {
            if (Avalonia.Application.Current != null &&
                Avalonia.Application.Current.TryFindResource(resourceKey, Avalonia.Application.Current.ActualThemeVariant, out var value) &&
                value is IBrush brush)
                return brush;
            return Brushes.Transparent;
        }

        /// <summary>Resolve a color from the current theme's resource dictionary.</summary>
        private Color ThemeColor(string resourceKey)
        {
            if (Avalonia.Application.Current != null &&
                Avalonia.Application.Current.TryFindResource(resourceKey, Avalonia.Application.Current.ActualThemeVariant, out var value) &&
                value is Color color)
                return color;
            return Colors.Transparent;
        }

        private void UpdateStatus(string brushKey, string text)
        {
            if (_statusIndicator != null)
            {
                _statusIndicator.Fill = ThemeBrush(brushKey) as IBrush ?? Brushes.Gray;
            }
            if (_statusText != null) _statusText.Text = text;
            // Update window title dynamically
            this.Title = string.IsNullOrEmpty(text) ? "PRoCon Frostbite" : $"PRoCon — {text}";
        }

        private void UpdateServerInfoPanel(string title, string details)
        {
            // Status is shown in bottom bar and dashboard — this is now a no-op
        }

        private void DrawGridOverlay()
        {
            if (_gridOverlay == null) return;
            _gridOverlay.Children.Clear();
            var brush = ThemeBrush("GridLineBrush");
            // Draw enough lines to cover a large window (2000px each direction)
            for (double x = 0; x < 2000; x += 40)
            {
                _gridOverlay.Children.Add(new Avalonia.Controls.Shapes.Line
                {
                    StartPoint = new Avalonia.Point(x, 0),
                    EndPoint = new Avalonia.Point(x, 2000),
                    Stroke = brush,
                    StrokeThickness = 1
                });
            }
            for (double y = 0; y < 2000; y += 40)
            {
                _gridOverlay.Children.Add(new Avalonia.Controls.Shapes.Line
                {
                    StartPoint = new Avalonia.Point(0, y),
                    EndPoint = new Avalonia.Point(2000, y),
                    Stroke = brush,
                    StrokeThickness = 1
                });
            }
        }

        private static readonly string[] TabNames = { "", "CHAT", "PLAYERS", "MAPS", "BANS", "RESERVED", "INFO",
            "SETTINGS", "PLUGINS", "ACCOUNTS", "EVENTS", "CONSOLE", "LAYER", "", "SPECTATORS", "PUNKBUSTER", "CHAT MOD" };

        private void UpdateBreadcrumb()
        {
            if (_breadcrumbBar == null) return;
            bool show = _selectedServer != null && _tabBarBorder?.IsVisible == true;
            _breadcrumbBar.IsVisible = show;
            if (!show) return;

            if (_breadcrumbServerName != null)
                _breadcrumbServerName.Text = _selectedServer?.ServerName ?? _selectedServer?.HostPort ?? "";
            if (_breadcrumbTabName != null && _activeTab >= 0 && _activeTab < TabNames.Length)
                _breadcrumbTabName.Text = TabNames[_activeTab];
        }

        private void UpdateContentVisibility()
        {
            bool hasServer = _selectedServer != null;
            bool connected = hasServer &&
                (_selectedServer.State == ServerConnectionState.Connected ||
                 _selectedServer.State == ServerConnectionState.Connecting);

            if (_disconnectedOverlay != null) _disconnectedOverlay.IsVisible = !connected;
            if (_tabBarBorder != null) _tabBarBorder.IsVisible = connected;
            UpdateBreadcrumb();
            if (!connected) RefreshDashboardCards();

            // Hide Layer tab for layer connections (can't manage a layer from a layer)
            if (_layerTabButton != null)
                _layerTabButton.IsVisible = !(_selectedServer?.IsLayerConnection == true);

            // Hide all tab content when disconnected
            if (!connected)
            {
                for (int i = 1; i <= 15; i++)
                {
                    if (_tabs != null && i < _tabs.Length && _tabs[i] != null) _tabs[i].IsVisible = false;
                }
            }

            // Update overlay content based on state

            if (!hasServer || _selectedServer.State == ServerConnectionState.Disconnected)
            {
                bool isLanding = !hasServer || _servers.Count == 0;
                if (_overlayTitle != null) _overlayTitle.Text = isLanding ? "Welcome" : "Disconnected";
                if (_overlayIcon != null) _overlayIcon.Text = isLanding ? "+" : "/";
                if (_disconnectedSubtext != null)
                    _disconnectedSubtext.Text = isLanding
                        ? "Add a game server to get started."
                        : $"Disconnected from {_selectedServer?.DisplayName ?? "server"}.\nClick Connect in the sidebar to reconnect.";
            }

            // Update landing page stats
            UpdateLandingStats();
        }

        private void UpdateDashboard(ServerEntry entry, FrostbiteClient game)
        {
            var info = entry.LastServerInfo;
            if (info == null) return;

            // Hero
            if (_dashServerName != null) _dashServerName.Text = info.ServerName ?? "Unknown";

            if (_dashGameType != null) _dashGameType.Text = game?.GameType ?? entry.GameType ?? "??";

            if (_dashServerVersion != null) _dashServerVersion.Text = entry.GameVersion ?? "??";

            string mapName = GameData.GetMapName(info.Map ?? "") ?? info.Map ?? "Unknown";
            string modeName = GameData.GetModeName(info.GameMode ?? "") ?? info.GameMode ?? "Unknown";
            if (_dashMapMode != null) _dashMapMode.Text = $"{mapName} — {modeName}";

            if (_dashPlayerCount != null) _dashPlayerCount.Text = $"{info.PlayerCount}/{info.MaxPlayerCount}";

            // Badges
            if (_dashRankedBadge != null)
            {
                _dashRankedBadge.Background = info.Ranked ? ThemeBrush("ToggleOnBrush") : ThemeBrush("ToggleOffBrush");
                if (_dashRankedText != null) _dashRankedText.Text = info.Ranked ? "RANKED" : "UNRANKED";
            }
            if (_dashPbBadge != null) _dashPbBadge.IsVisible = info.PunkBuster;

            // Stats cards
            if (_dashRound != null) _dashRound.Text = $"{info.CurrentRound + 1} / {info.TotalRounds}";

            if (_dashUptime != null && info.ServerUptime > 0)
            {
                var ts = TimeSpan.FromSeconds(info.ServerUptime);
                _dashUptime.Text = ts.TotalHours >= 24
                    ? $"{(int)ts.TotalDays}d {ts.Hours}h"
                    : ts.TotalHours >= 1
                        ? $"{(int)ts.TotalHours}h {ts.Minutes}m"
                        : $"{ts.Minutes}m";
            }

            if (_dashRoundTime != null && info.RoundTime > 0)
            {
                var rt = TimeSpan.FromSeconds(info.RoundTime);
                _dashRoundTime.Text = rt.TotalHours >= 1 ? $"{(int)rt.TotalHours}h {rt.Minutes}m" : $"{rt.Minutes}m {rt.Seconds}s";
            }

            if (_dashRegion != null) _dashRegion.Text = info.ServerCountry ?? info.ServerRegion ?? info.PingSite ?? "--";

            // Team scores
            if (info.TeamScores != null)
            {
                for (int i = 0; i < info.TeamScores.Count && i < 2; i++)
                {
                    if (_dashTeamScores[i] != null)
                        _dashTeamScores[i].Text = info.TeamScores[i].Score.ToString("F0");
                }
            }

            // Connection details
            if (_dashConnectionInfo != null)
            {
                _dashConnectionInfo.Text = $"IP: {entry.HostPort}\n" +
                                $"Game: {game?.GameType ?? "?"} {entry.GameVersion}\n" +
                                $"Build: {game?.VersionNumber ?? "?"}\n" +
                                $"PunkBuster: {(info.PunkBuster ? $"Active ({info.PunkBusterVersion})" : "Inactive")}\n" +
                                $"Password: {(info.Passworded ? "Yes" : "No")}\n" +
                                $"Join Queue: {(info.JoinQueueEnabled ? "Enabled" : "Disabled")}\n" +
                                $"External: {info.ExternalGameIpandPort ?? "N/A"}";
            }

            // Kill feed
            if (_killFeedList != null) _killFeedList.ItemsSource = entry.KillFeed;

            // Player graph
            DrawPlayerGraph(entry);
        }

        private void DrawPlayerGraph(ServerEntry entry)
        {
            if (_playerGraphCanvas == null || entry.PlayerHistory.Count < 2) return;

            _playerGraphCanvas.Children.Clear();

            double w = _playerGraphCanvas.Bounds.Width > 0 ? _playerGraphCanvas.Bounds.Width : 300;
            double h = _playerGraphCanvas.Bounds.Height > 0 ? _playerGraphCanvas.Bounds.Height : 120;
            int maxPlayers = entry.LastServerInfo?.MaxPlayerCount ?? 64;
            if (maxPlayers <= 0) maxPlayers = 64;

            var points = entry.PlayerHistory;
            double xStep = w / Math.Max(points.Count - 1, 1);

            // Draw grid lines
            for (int i = 0; i <= 4; i++)
            {
                double y = h - (h * i / 4.0);
                var gridLine = new Avalonia.Controls.Shapes.Line
                {
                    StartPoint = new Avalonia.Point(0, y),
                    EndPoint = new Avalonia.Point(w, y),
                    Stroke = ThemeBrush("GridLineBrush"),
                    StrokeThickness = 1
                };
                _playerGraphCanvas.Children.Add(gridLine);

                // Label
                int val = maxPlayers * i / 4;
                var label = new TextBlock
                {
                    Text = val.ToString(),
                    FontSize = 9,
                    Foreground = ThemeBrush("TextDisabledBrush")
                };
                Canvas.SetLeft(label, 2);
                Canvas.SetTop(label, y - 12);
                _playerGraphCanvas.Children.Add(label);
            }

            // Draw filled area + line
            var geometry = new Avalonia.Media.StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(new Avalonia.Point(0, h), true);
                for (int i = 0; i < points.Count; i++)
                {
                    double x = i * xStep;
                    double y = h - (h * Math.Min(points[i].Count, maxPlayers) / (double)maxPlayers);
                    ctx.LineTo(new Avalonia.Point(x, y));
                }
                ctx.LineTo(new Avalonia.Point((points.Count - 1) * xStep, h));
                ctx.EndFigure(true);
            }

            // Fill
            var fill = new Avalonia.Controls.Shapes.Path
            {
                Data = geometry,
                Fill = ThemeBrush("GridLineBrush"),
            };
            _playerGraphCanvas.Children.Add(fill);

            // Line on top
            var lineGeometry = new Avalonia.Media.StreamGeometry();
            using (var ctx = lineGeometry.Open())
            {
                double x0 = 0, y0 = h - (h * Math.Min(points[0].Count, maxPlayers) / (double)maxPlayers);
                ctx.BeginFigure(new Avalonia.Point(x0, y0), false);
                for (int i = 1; i < points.Count; i++)
                {
                    double x = i * xStep;
                    double y = h - (h * Math.Min(points[i].Count, maxPlayers) / (double)maxPlayers);
                    ctx.LineTo(new Avalonia.Point(x, y));
                }
                ctx.EndFigure(false);
            }

            var line = new Avalonia.Controls.Shapes.Path
            {
                Data = lineGeometry,
                Stroke = ThemeBrush("PrimaryBrush"),
                StrokeThickness = 2
            };
            _playerGraphCanvas.Children.Add(line);

            // Current value dot
            if (points.Count > 0)
            {
                double lastX = (points.Count - 1) * xStep;
                double lastY = h - (h * Math.Min(points[points.Count - 1].Count, maxPlayers) / (double)maxPlayers);
                var dot = new Avalonia.Controls.Shapes.Ellipse
                {
                    Width = 6,
                    Height = 6,
                    Fill = ThemeBrush("PrimaryBrush")
                };
                Canvas.SetLeft(dot, lastX - 3);
                Canvas.SetTop(dot, lastY - 3);
                _playerGraphCanvas.Children.Add(dot);
            }

            // Time range label
            if (_dashGraphRange != null && points.Count > 1)
            {
                var span = points[points.Count - 1].Time - points[0].Time;
                _dashGraphRange.Text = span.TotalMinutes < 2 ? "Just started" : $"Last {(int)span.TotalMinutes} minutes";
            }
        }

        private void UpdateLandingStats()
        {
            int totalServers = _servers.Count;
            int connectedCount = 0;
            int totalPlayers = 0;
            int totalSlots = 0;
            foreach (var s in _servers)
            {
                if (s.IsConnected) connectedCount++;
                if (s.LastServerInfo != null)
                {
                    totalPlayers += s.LastServerInfo.PlayerCount;
                    totalSlots += s.LastServerInfo.MaxPlayerCount;
                }
            }

            if (_landingServerCount != null) _landingServerCount.Text = totalServers.ToString();
            if (_landingConnectedCount != null) _landingConnectedCount.Text = connectedCount.ToString();
            if (_landingTotalPlayers != null) _landingTotalPlayers.Text = totalSlots > 0 ? $"{totalPlayers}/{totalSlots}" : totalPlayers.ToString();
        }

        private void UpdateSidebarButtons()
        {
            bool hasSelection = _selectedServer != null;
            bool connected = _selectedServer?.IsConnected == true;
            bool connecting = _selectedServer?.State == ServerConnectionState.Connecting;
            ShowConnectButton(hasSelection && !connected && !connecting);
            ShowDisconnectButton(hasSelection && (connected || connecting));
            ShowRemoveButton(hasSelection);
            ShowEditButton(hasSelection);

            // Auto-connect toggle — always visible when a server is selected
            if (_autoConnectButton != null)
            {
                _autoConnectButton.IsVisible = hasSelection;
                if (hasSelection)
                {
                    var client = GetClient(_selectedServer.HostPort);
                    bool autoOn = client?.AutomaticallyConnect ?? false;
                    _autoConnectButton.Content = autoOn
                        ? Services.Loc.T("action.autoconnect.on", "AUTO-CONNECT: ON")
                        : Services.Loc.T("action.autoconnect.off", "AUTO-CONNECT: OFF");
                }
            }
        }

        private void ShowConnectButton(bool show)
        {
            if (_connectSelectedButton != null) _connectSelectedButton.IsVisible = show;
        }

        private void ShowDisconnectButton(bool show)
        {
            if (_disconnectButton != null) _disconnectButton.IsVisible = show;
        }

        private void ShowRemoveButton(bool show)
        {
            if (_removeServerButton != null) _removeServerButton.IsVisible = show;
        }

        private void ShowEditButton(bool show)
        {
            if (_editServerButton != null) _editServerButton.IsVisible = show;
        }

        private async void OnEditServer(object sender, RoutedEventArgs e)
        {
            if (_selectedServer == null) return;

            var client = GetClient(_selectedServer.HostPort);
            if (client == null) return;

            var dialog = new AddServerDialog();
            dialog.SetEditMode(
                client.HostName,
                client.Port,
                client.Password,
                client.Username,
                _selectedServer.IsLayerConnection);
            await dialog.ShowDialog(this);

            if (!dialog.Confirmed) return;

            string newHostPort = $"{dialog.Host}:{dialog.Port}";
            bool addressChanged = !string.Equals(newHostPort, _selectedServer.HostPort, StringComparison.OrdinalIgnoreCase);

            if (addressChanged)
            {
                // Address changed — remove old connection and create new one
                bool wasConnected = client.State == PRoCon.Core.Remote.ConnectionState.Connected;
                client.AutomaticallyConnect = false;
                client.Shutdown();
                _application.Connections.Remove(_selectedServer.HostPort);
                _wiredClients.Remove(_selectedServer.HostPort);
                _wiredGameEntries.Remove(_selectedServer);
                _wiredConsoles.Remove(_selectedServer.HostPort);
                _serverLookup.Remove(_selectedServer.HostPort);
                _servers.Remove(_selectedServer);

                var newClient = _application.AddConnection(dialog.Host, dialog.Port,
                    string.IsNullOrEmpty(dialog.Username) ? "default" : dialog.Username, dialog.Password);
                if (newClient != null)
                {
                    var entry = EnsureServerEntry(newHostPort);
                    WireClientEvents(newClient, entry);
                    _selectedServer = entry;
                    newClient.AutomaticallyConnect = wasConnected;
                    LoadServerView(entry);
                }
            }
            else
            {
                // Same address — just update password/username
                bool needsReconnect = false;

                if (client.Password != dialog.Password)
                {
                    client.Password = dialog.Password;
                    needsReconnect = client.State == PRoCon.Core.Remote.ConnectionState.Connected;
                }

                if (!string.IsNullOrEmpty(dialog.Username) && client.Username != dialog.Username)
                {
                    client.Username = dialog.Username;
                    needsReconnect |= client.State == PRoCon.Core.Remote.ConnectionState.Connected;
                }

                if (needsReconnect)
                {
                    client.Shutdown();
                    client.AutomaticallyConnect = true;
                }
            }

            UpdateSidebarButtons();
            UpdateConnectionCount();
            _application.SaveMainConfig();
            UpdateStatus("TextSecondaryBrush", "Server settings updated");
        }

        private void UpdateConnectionCount()
        {
            if (_connectionCountText == null) return;

            int connected = 0;
            foreach (var s in _servers)
                if (s.IsConnected) connected++;

            _connectionCountText.Text = $"{connected}/{_servers.Count} connected";
        }

        private void SortAndGroupServers()
        {
            var sorted = _servers
                .OrderBy(s => string.IsNullOrEmpty(s.GameType) ? "~~~" : s.GameType)
                .ThenBy(s => s.DisplayName ?? s.HostPort)
                .ToList();

            for (int i = 0; i < sorted.Count; i++)
            {
                int currentIndex = _servers.IndexOf(sorted[i]);
                if (currentIndex != i)
                    _servers.Move(currentIndex, i);
            }

            string lastGame = null;
            bool isFirst = true;
            foreach (var s in _servers)
            {
                string game = string.IsNullOrEmpty(s.GameType) ? "Pending" : s.GameType;
                bool newGroup = game != lastGame;
                s.ShowGameHeader = newGroup && !isFirst;
                lastGame = game;
                isFirst = false;
            }
        }

        private void UpdateTeamPanels(ServerEntry entry)
        {
            bool hasTeam3 = entry.TeamPlayers.ContainsKey(3) && entry.TeamPlayers[3].Count > 0;
            bool hasTeam4 = entry.TeamPlayers.ContainsKey(4) && entry.TeamPlayers[4].Count > 0;
            bool hasFourTeams = hasTeam3 || hasTeam4;

            // Update grid layout: 2 cols always, add second row only for 4-team modes
            if (_teamGrid != null)
            {
                _teamGrid.RowDefinitions.Clear();
                if (hasFourTeams)
                {
                    _teamGrid.RowDefinitions.Add(new RowDefinition(GridLength.Star));
                    _teamGrid.RowDefinitions.Add(new RowDefinition(GridLength.Star));
                }
                else
                {
                    _teamGrid.RowDefinitions.Add(new RowDefinition(GridLength.Star));
                }
            }

            // Snapshot selected player names before updating ItemsSource
            var selectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var allLists = new ListBox[] { _teamLists[0], _teamLists[1], _teamLists[2], _teamLists[3], _spectatorList, _commanderList };
            foreach (var lb in allLists)
            {
                if (lb?.SelectedItems == null) continue;
                foreach (var item in lb.SelectedItems)
                    if (item is PlayerDisplayInfo p)
                        selectedNames.Add(p.Name);
            }

            for (int t = 0; t < 4; t++)
            {
                var players = entry.TeamPlayers.ContainsKey(t + 1) ? entry.TeamPlayers[t + 1] : new List<PlayerDisplayInfo>();

                if (_teamLists[t] != null)
                {
                    // Never bind to the mutable TeamPlayers list directly: it is
                    // cleared and repopulated before this method runs, which leaves
                    // Avalonia's selection indices pointing past the end of the view.
                    if (entry.GroupBySquad)
                    {
                        // Build mixed list with squad headers interleaved
                        var grouped = players.GroupBy(p => p.Squad).OrderBy(g => g.Key);
                        var mixedItems = new List<object>();
                        foreach (var group in grouped)
                        {
                            string squadName = group.Key > 0 && group.Key < 27
                                ? new[] { "-", "Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot",
                                    "Golf", "Hotel", "India", "Juliet", "Kilo", "Lima", "Mike",
                                    "November", "Oscar", "Papa", "Quebec", "Romeo", "Sierra",
                                    "Tango", "Uniform", "Victor", "Whiskey", "X-Ray", "Yankee", "Zulu" }[group.Key]
                                : group.Key == 0 ? "No Squad" : $"Squad {group.Key}";
                            mixedItems.Add(new SquadHeaderItem { SquadName = squadName, PlayerCount = group.Count() });
                            mixedItems.AddRange(group.OrderByDescending(p => p.Score));
                        }
                        // Clear fixed template so Avalonia uses type-based matching
                        _teamLists[t].ItemTemplate = null;
                        _teamLists[t].ItemsSource = mixedItems;
                    }
                    else
                    {
                        // Restore fixed template for flat view
                        if (_teamLists[t].ItemTemplate == null)
                            _teamLists[t].ItemTemplate = (Avalonia.Controls.Templates.IDataTemplate)this.FindResource("PlayerItemTemplate");
                        _teamLists[t].ItemsSource = players.ToList();
                    }

                    // Restore selections by name
                    if (selectedNames.Count > 0)
                    {
                        foreach (var item in _teamLists[t].ItemsSource)
                            if (item is PlayerDisplayInfo p && selectedNames.Contains(p.Name))
                                _teamLists[t].SelectedItems.Add(p);
                    }
                }

                if (_teamHeaders[t] != null)
                {
                    string teamName = entry.TeamNames.TryGetValue(t + 1, out var tn) ? tn : $"Team {t + 1}";
                    _teamHeaders[t].Text = $"{teamName} ({players.Count})";
                }

                if (_ticketCounts != null && _ticketCounts[t] != null)
                {
                    int tickets = entry.TeamTickets.TryGetValue(t + 1, out var tk) ? tk : 0;
                    _ticketCounts[t].Text = tickets > 0 ? tickets.ToString("N0") : "";
                }
                if (_ticketBars != null && _ticketBars[t] != null && entry.TargetTickets > 0)
                {
                    int tickets = entry.TeamTickets.TryGetValue(t + 1, out var tk2) ? tk2 : 0;
                    double pct = System.Math.Clamp((double)tickets / entry.TargetTickets, 0, 1);
                    _ticketBars[t].Width = pct * 50;
                }

                // Show teams 3 and 4 only if they have players
                if (t >= 2 && _teamPanels[t] != null)
                    _teamPanels[t].IsVisible = players.Count > 0;
            }

            // Spectators
            if (_spectatorList != null)
            {
                _spectatorList.ItemsSource = entry.Spectators.ToList();
                if (selectedNames.Count > 0)
                    foreach (var p in entry.Spectators)
                        if (selectedNames.Contains(p.Name))
                            _spectatorList.SelectedItems.Add(p);
            }
            if (_spectatorHeader != null)
                _spectatorHeader.Text = $"Spectators ({entry.Spectators.Count})";
            if (_spectatorPanel != null)
                _spectatorPanel.IsVisible = entry.Spectators.Count > 0;

            // Commanders
            if (_commanderList != null)
            {
                _commanderList.ItemsSource = entry.Commanders.ToList();
                if (selectedNames.Count > 0)
                    foreach (var p in entry.Commanders)
                        if (selectedNames.Contains(p.Name))
                            _commanderList.SelectedItems.Add(p);
            }
            if (_commanderHeader != null)
                _commanderHeader.Text = $"Commanders ({entry.Commanders.Count})";
            if (_commanderPanel != null)
                _commanderPanel.IsVisible = entry.Commanders.Count > 0;

            // Player count summary
            if (_playerCountSummary != null)
            {
                int total = 0;
                for (int t = 1; t <= 4; t++)
                    total += entry.TeamPlayers.ContainsKey(t) ? entry.TeamPlayers[t].Count : 0;
                total += entry.Spectators.Count + entry.Commanders.Count;
                _playerCountSummary.Text = $"{total}/{entry.MaxPlayerCount} players";
            }
        }

        private void RefreshPlayerList()
        {
            var client = SelectedClient;
            if (client?.Game != null)
                client.Game.SendAdminListPlayersPacket(new CPlayerSubset(CPlayerSubset.PlayerSubsetType.All));
        }

        // --- Player Context Menu Handlers ---

        private PlayerDisplayInfo GetPlayerFromMenuContext(object sender)
        {
            if (sender is MenuItem menuItem && menuItem.DataContext is PlayerDisplayInfo player)
                return player;
            return null;
        }

        private bool _suppressSelectionChanged;

        private void OnPlayerListSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelectionChanged) return;

            var sourceList = sender as ListBox;
            var allLists = new ListBox[] { _teamLists[0], _teamLists[1], _teamLists[2], _teamLists[3], _spectatorList, _commanderList };

            // If the source list has a new selection, clear all OTHER lists
            // This gives standard single-click-selects-one behavior across lists
            if (sourceList != null && e.AddedItems.Count > 0)
            {
                _suppressSelectionChanged = true;
                foreach (var lb in allLists)
                {
                    if (lb != null && lb != sourceList)
                        lb.SelectedItems.Clear();
                }
                _suppressSelectionChanged = false;
            }

            // Gather all selected players
            var selected = new List<PlayerDisplayInfo>();
            foreach (var lb in allLists)
            {
                if (lb?.SelectedItems == null) continue;
                foreach (var item in lb.SelectedItems)
                {
                    if (item is PlayerDisplayInfo p)
                        selected.Add(p);
                }
            }

            _playerActionsPanel?.SetSelectedPlayers(selected);
        }

        private void OnPlayerKill(object sender, RoutedEventArgs e)
        {
            var player = GetPlayerFromMenuContext(sender);
            var client = SelectedClient;
            if (player == null || client == null) return;

            client.SendRequest(new List<string> { "admin.killPlayer", player.Name });
        }

        private async void OnPlayerKick(object sender, RoutedEventArgs e)
        {
            var player = GetPlayerFromMenuContext(sender);
            var client = SelectedClient;
            if (player == null || client == null) return;

            var dialog = new TextInputDialog("Kick Player", $"Reason for kicking {player.Name}:", "Kicked by admin");
            await dialog.ShowDialog(this);

            if (dialog.Confirmed)
            {
                string reason = string.IsNullOrWhiteSpace(dialog.ResultText) ? "Kicked by admin" : dialog.ResultText;
                client.SendRequest(new List<string> { "admin.kickPlayer", player.Name, reason });
            }
        }

        private void MovePlayerToTeam(object sender, int teamId)
        {
            var player = GetPlayerFromMenuContext(sender);
            var client = SelectedClient;
            if (player == null || client == null) return;

            client.SendRequest(new List<string> { "admin.movePlayer", player.Name, teamId.ToString(), "0", "true" });
        }

        private void OnPlayerMoveTeam1(object sender, RoutedEventArgs e) => MovePlayerToTeam(sender, 1);
        private void OnPlayerMoveTeam2(object sender, RoutedEventArgs e) => MovePlayerToTeam(sender, 2);
        private void OnPlayerMoveTeam3(object sender, RoutedEventArgs e) => MovePlayerToTeam(sender, 3);
        private void OnPlayerMoveTeam4(object sender, RoutedEventArgs e) => MovePlayerToTeam(sender, 4);

        private async void OnPlayerBan(object sender, RoutedEventArgs e)
        {
            var player = GetPlayerFromMenuContext(sender);
            var client = SelectedClient;
            if (player == null || client == null) return;

            var dialog = new TextInputDialog("Ban Player", $"Reason for banning {player.Name}:", "Banned by admin");
            await dialog.ShowDialog(this);

            if (dialog.Confirmed)
            {
                string reason = string.IsNullOrWhiteSpace(dialog.ResultText) ? "Banned by admin" : dialog.ResultText;
                client.SendRequest(new List<string> { "banList.add", "name", player.Name, "perm", reason });
                client.SendRequest(new List<string> { "banList.save" });
            }
        }

        private void OnPlayerCopyName(object sender, RoutedEventArgs e)
        {
            var player = GetPlayerFromMenuContext(sender);
            if (player == null) return;

            TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(player.Name);
        }

        private void OnViewByScore(object sender, RoutedEventArgs e)
        {
            if (_selectedServer == null) return;
            _selectedServer.GroupBySquad = false;
            UpdateViewToggleButtons();
            UpdateTeamPanels(_selectedServer);
        }

        private void OnViewBySquad(object sender, RoutedEventArgs e)
        {
            if (_selectedServer == null) return;
            _selectedServer.GroupBySquad = true;
            UpdateViewToggleButtons();
            UpdateTeamPanels(_selectedServer);
        }

        private void UpdateViewToggleButtons()
        {
            bool bySquad = _selectedServer?.GroupBySquad ?? false;
            if (_viewByScoreBtn != null)
            {
                _viewByScoreBtn.Background = (Avalonia.Media.IBrush)(bySquad
                    ? FindThemeBrush("ButtonSecondaryBrush") : FindThemeBrush("PrimaryBrush"));
                _viewByScoreBtn.Foreground = (Avalonia.Media.IBrush)(bySquad
                    ? FindThemeBrush("TextSecondaryBrush") : FindThemeBrush("BackgroundBrush"));
            }
            if (_viewBySquadBtn != null)
            {
                _viewBySquadBtn.Background = (Avalonia.Media.IBrush)(bySquad
                    ? FindThemeBrush("PrimaryBrush") : FindThemeBrush("ButtonSecondaryBrush"));
                _viewBySquadBtn.Foreground = (Avalonia.Media.IBrush)(bySquad
                    ? FindThemeBrush("BackgroundBrush") : FindThemeBrush("TextSecondaryBrush"));
            }
        }

        private object FindThemeBrush(string name)
        {
            if (this.TryFindResource(name, this.ActualThemeVariant, out object brush))
                return brush;
            return Avalonia.Media.Brushes.Gray;
        }

        private async void OnPlayerCopyGUID(object sender, RoutedEventArgs e)
        {
            var player = GetPlayerFromMenuContext(sender);
            if (player == null || string.IsNullOrEmpty(player.GUID)) return;

            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.Clipboard != null)
                await topLevel.Clipboard.SetTextAsync(player.GUID);
        }
    }
}
