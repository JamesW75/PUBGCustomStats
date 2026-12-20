using Microsoft.EntityFrameworkCore;
using PUBGCustomStats.Data;
using PUBGCustomStats.Logic;
using System;
using System.Text.Json;
using System.Text;
using PUBGCustomStats.Desktop.ViewModels;
using System.Linq;

namespace PUBGCustomStats.Desktop
{
    public partial class MainPage : ContentPage
    {
        private static readonly SemaphoreSlim ConsoleOutputLock = new(1, 1);
        int count = 0;
        // helper to get named controls from XAML
        private T? GetControl<T>(string name) where T : class
        {
            try
            {
                return this.FindByName<T>(name);
            }
            catch
            {
                return null;
            }
        }

        private void OnBrowserBackClicked(object? sender, EventArgs e)
        {
            var browser = GetControl<WebView>("BrowserView");
            if (browser != null && browser.CanGoBack)
                browser.GoBack();
        }

        private void OnBrowserForwardClicked(object? sender, EventArgs e)
        {
            var browser = GetControl<WebView>("BrowserView");
            if (browser != null && browser.CanGoForward)
                browser.GoForward();
        }

        private void OnBrowserHomeClicked(object? sender, EventArgs e)
        {
            var browser = GetControl<WebView>("BrowserView");
            browser?.Source = "http://localhost:5209/";
        }

        private void OnBrowserReloadClicked(object? sender, EventArgs e)
        {
            var browser = GetControl<WebView>("BrowserView");
            if (browser != null)
            {
                var src = browser.Source;
                browser.Source = null;
                browser.Source = src;
            }
        }
        private void OnBrowserGoClicked(object? sender, EventArgs e)
        {
            var browser = GetControl<WebView>("BrowserView");
            var urlEntry = GetControl<Entry>("BrowserUrlEntry");
            if (browser == null || urlEntry == null)
                return;

            var url = urlEntry.Text?.Trim();
            if (string.IsNullOrWhiteSpace(url))
                url = "http://localhost:5209/";

            // Ensure scheme
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = "http://" + url;
            }

            browser.Source = url;
        }

        // Add button handlers (stubs)
        private async void OnAddSeasonClicked(object? sender, EventArgs e)
        {
            await DisplayAlert("Add Season", "Add Season clicked", "OK");
        }

        private async void OnAddSessionClicked(object? sender, EventArgs e)
        {
            var currentSeason = _seasonItems?.FirstOrDefault(item => item.Season.IsCurrentSeason);
            if (currentSeason == null)
            {
                await DisplayAlert("Add Session", "There is no current season. Create or mark a season as current first.", "OK");
                return;
            }

            ShowEditorPanel();
            GetControl<Button>("DeleteMatchButton")?.SetValue(IsVisibleProperty, false);
            _selectedSeason = null;
            _selectedSession = null;
            _selectedMatch = null;
            _matchCreationSessionGuid = null;
            _sessionCreationSeasonGuid = currentSeason.Season.SeasonGuid;

            var heading = GetControl<Label>("EditorHeadingLabel");
            var nameEntry = GetControl<Entry>("EditorNameEntry");
            var dateEntry = GetControl<Entry>("EditorDateEntry");
            var dateLabel = GetControl<Label>("EditorDateLabel");
            var doNotCountLabel = GetControl<Label>("EditorDoNotCountLabel");
            var doNotCount = GetControl<Switch>("EditorDoNotCountSwitch");
            var mapNameLabel = GetControl<Label>("EditorMapNameLabel");
            var mapLabel = GetControl<Label>("EditorMapLabel");
            GetControl<Label>("EditorMatchGuidLabel")?.SetValue(IsVisibleProperty, false);
            GetControl<Entry>("EditorMatchGuidEntry")?.SetValue(IsVisibleProperty, false);

            heading?.SetValue(Label.TextProperty, "Add Session");
            nameEntry?.SetValue(Entry.TextProperty, string.Empty);
            dateEntry?.SetValue(Entry.TextProperty, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            if (dateEntry != null) dateEntry.IsVisible = true;
            if (dateLabel != null) dateLabel.IsVisible = false;
            if (doNotCountLabel != null) doNotCountLabel.IsVisible = false;
            if (doNotCount != null) doNotCount.IsVisible = false;
            if (mapNameLabel != null) mapNameLabel.IsVisible = false;
            if (mapLabel != null)
            {
                mapLabel.Text = string.Empty;
                mapLabel.IsVisible = false;
            }
            HideMatchDisplaySettings();
            GetControl<WebView>("BrowserView")?.SetValue(WebView.SourceProperty, "http://localhost:5209/");

            ClearSelection();
            currentSeason.IsExpanded = true;
        }

        private async void OnGetMatchesClicked(object? sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_connectionString))
            {
                await DisplayAlert("Get Matches", "The database connection is not available.", "OK");
                return;
            }

            var gamerTag = await DisplayPromptAsync("Get Matches", "Enter gamer tag", placeholder: "Gamer tag");
            if (string.IsNullOrWhiteSpace(gamerTag))
                return;

            try
            {
                var optionsBuilder = new DbContextOptionsBuilder<PUBGCustomStatsContext>();
                optionsBuilder.UseSqlite(_connectionString);
                var options = optionsBuilder.Options;
                var apiKey = new Config(options).GetAPIKey();
                if (string.IsNullOrWhiteSpace(apiKey))
                {
                    await DisplayAlert("Get Matches", "PUBG API key is not configured. Set the API key before searching for matches.", "OK");
                    return;
                }

                var currentSessionGuid = new Session(options).GetCurrentSession();

                var recentMatches = await Task.Run(() =>
                {
                    var integrationService = new PUBGCustomStats.Integration.IntegrationService(apiKey);
                    var playerLogic = new PUBGCustomStats.Logic.Player(options, integrationService);
                    var matchLogic = new PUBGCustomStats.Logic.Match(options, integrationService);
                    var existingMatchGuids = matchLogic.ListMatches().Select(match => match.MatchGuid).ToHashSet();

                    var newMatchGuids = playerLogic.GetRecentMatches(gamerTag.Trim())
                        .Distinct()
                        .Where(matchGuid => !existingMatchGuids.Contains(matchGuid))
                        .ToList();
                    var matchItems = new List<PUBGCustomStats.Desktop.ViewModels.MatchImportItem>();

                    foreach (var matchGuid in newMatchGuids)
                    {
                        var matchData = integrationService.GetMatch(matchGuid);
                        var attributes = matchData?.data?.attributes;
                        var matchType = attributes == null
                            ? "Unknown"
                            : $"{(attributes.isCustomMatch ? "Custom" : "Normal")} {PUBGCustomStats.Logic.Match.GetGameMode(attributes.gameMode)}";
                        var map = PUBGCustomStats.Logic.Match.GetMapName(attributes?.mapName);
                        var startDateTime = attributes == null
                            ? "Unknown"
                            : attributes.createdAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

                        matchItems.Add(new PUBGCustomStats.Desktop.ViewModels.MatchImportItem
                        {
                            MatchGuid = matchGuid,
                            MatchType = matchType,
                            Map = map,
                            StartDateTime = startDateTime
                        });
                    }

                    return matchItems;
                });

                if (recentMatches.Count == 0)
                {
                    await DisplayAlert("Get Matches", "No new recent matches were found for that gamer tag.", "OK");
                    return;
                }

                _matchImportSessionGuid = currentSessionGuid;
                _matchImportItems = new System.Collections.ObjectModel.ObservableCollection<PUBGCustomStats.Desktop.ViewModels.MatchImportItem>(recentMatches);
                GetControl<CollectionView>("MatchImportMatchesView")!.ItemsSource = _matchImportItems;
                GetControl<Label>("MatchImportHeadingLabel")!.Text = $"Recent matches for {gamerTag.Trim()} — select the matches to add";
                GetControl<Border>("EditorPanel")!.IsVisible = false;
                GetControl<Border>("MatchImportPanel")!.IsVisible = true;
                ClearSelection();
            }
            catch (Exception ex)
            {
                await DisplayAlert("Get Matches", $"Unable to get matches: {ex.Message}", "OK");
            }
        }

        private async void OnAddSelectedMatchesClicked(object? sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_connectionString))
            {
                await DisplayAlert("Get Matches", "The database connection is not available.", "OK");
                return;
            }

            if (!_matchImportSessionGuid.HasValue)
            {
                await DisplayAlert("Get Matches", "Choose a current session before importing matches.", "OK");
                return;
            }

            var selectedMatches = _matchImportItems
                .Where(item => item.IsSelected)
                .Select(item => (MatchGuid: item.MatchGuid, MatchName: string.IsNullOrWhiteSpace(item.MatchName) ? null : item.MatchName.Trim()))
                .ToList();
            if (selectedMatches.Count == 0)
            {
                await DisplayAlert("Get Matches", "Select at least one match to add.", "OK");
                return;
            }

            try
            {
                var optionsBuilder = new DbContextOptionsBuilder<PUBGCustomStatsContext>();
                optionsBuilder.UseSqlite(_connectionString);
                var options = optionsBuilder.Options;
                var apiKey = new Config(options).GetAPIKey();
                if (string.IsNullOrWhiteSpace(apiKey))
                {
                    await DisplayAlert("Get Matches", "PUBG API key is not configured. Set the API key before importing matches.", "OK");
                    return;
                }

                var sessionGuid = _matchImportSessionGuid.Value;

                var importResult = await RunWithConsoleOutputAsync("Adding selected matches...", () =>
                {
                    var integrationService = new PUBGCustomStats.Integration.IntegrationService(apiKey);
                    var matchLogic = new PUBGCustomStats.Logic.Match(options, integrationService);
                    var failures = new List<string>();
                    var addedCount = 0;

                    foreach (var match in selectedMatches)
                    {
                        try
                        {
                            Console.WriteLine($"Adding match {match.MatchGuid}...");
                            matchLogic.AddMatch(match.MatchGuid, sessionGuid, match.MatchName);
                            addedCount++;
                            Console.WriteLine($"Finished adding match {match.MatchGuid}.");
                        }
                        catch (Exception ex)
                        {
                            failures.Add($"{match.MatchGuid}: {ex.Message}");
                            Console.WriteLine($"Failed to add match {match.MatchGuid}: {ex.Message}");
                        }
                    }

                    var existingMatchGuids = matchLogic.ListMatches().Select(match => match.MatchGuid).ToHashSet();
                    return (AddedCount: addedCount, Failures: failures, ExistingMatchGuids: existingMatchGuids);
                });

                LoadSeasons();
                foreach (var item in _matchImportItems.Where(item => importResult.ExistingMatchGuids.Contains(item.MatchGuid)).ToList())
                    _matchImportItems.Remove(item);

                GetControl<Label>("MatchImportHeadingLabel")!.Text = $"{_matchImportItems.Count} new recent match(es) available";
                var message = $"Added {importResult.AddedCount} match(es).";
                if (importResult.Failures.Count > 0)
                    message += Environment.NewLine + Environment.NewLine + "Some matches could not be added:" + Environment.NewLine + string.Join(Environment.NewLine, importResult.Failures);
                await DisplayAlert("Get Matches", message, "OK");
            }
            catch (Exception ex)
            {
                await DisplayAlert("Get Matches", $"Unable to add selected matches: {ex.Message}", "OK");
            }
        }

        private void OnCancelMatchImportClicked(object? sender, EventArgs e)
        {
            GetControl<Border>("MatchImportPanel")!.IsVisible = false;
            GetControl<Border>("EditorPanel")!.IsVisible = true;
            _matchImportSessionGuid = null;
        }

        private void ShowEditorPanel()
        {
            GetControl<Border>("MatchImportPanel")!.IsVisible = false;
            GetControl<Border>("EditorPanel")!.IsVisible = true;
            _matchImportSessionGuid = null;
        }

        private async void OnAddMatchClicked(object? sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_connectionString))
            {
                await DisplayAlert("Add Match", "The database connection is not available.", "OK");
                return;
            }

            try
            {
                var optionsBuilder = new DbContextOptionsBuilder<PUBGCustomStatsContext>();
                optionsBuilder.UseSqlite(_connectionString);
                var sessionLogic = new Session(optionsBuilder.Options);
                var currentSessionGuid = sessionLogic.GetCurrentSession();
                var currentSession = _seasonItems?
                    .SelectMany(season => season.Sessions)
                    .FirstOrDefault(session => session.Session.SessionGuid == currentSessionGuid);
                if (currentSession == null)
                {
                    await DisplayAlert("Add Match", "The current session is not available in the session list.", "OK");
                    return;
                }

                ShowEditorPanel();
                GetControl<Button>("DeleteMatchButton")?.SetValue(IsVisibleProperty, false);
                _selectedSeason = null;
                _selectedSession = null;
                _selectedMatch = null;
                _sessionCreationSeasonGuid = null;
                _matchCreationSessionGuid = currentSessionGuid;

                GetControl<Label>("EditorHeadingLabel")?.SetValue(Label.TextProperty, "Add Match");
                GetControl<Entry>("EditorNameEntry")?.SetValue(Entry.TextProperty, string.Empty);
                GetControl<Entry>("EditorMatchGuidEntry")?.SetValue(Entry.TextProperty, string.Empty);
                GetControl<Label>("EditorMatchGuidLabel")?.SetValue(IsVisibleProperty, true);
                GetControl<Entry>("EditorMatchGuidEntry")?.SetValue(IsVisibleProperty, true);
                GetControl<Entry>("EditorDateEntry")?.SetValue(IsVisibleProperty, false);
                GetControl<Label>("EditorDateLabel")?.SetValue(IsVisibleProperty, false);
                GetControl<Label>("EditorMapNameLabel")?.SetValue(IsVisibleProperty, false);
                GetControl<Label>("EditorMapLabel")?.SetValue(IsVisibleProperty, false);
                GetControl<Label>("EditorDoNotCountLabel")?.SetValue(IsVisibleProperty, true);
                GetControl<Switch>("EditorDoNotCountSwitch")?.SetValue(IsVisibleProperty, true);
                GetControl<Switch>("EditorDoNotCountSwitch")?.SetValue(Switch.IsToggledProperty, false);
                foreach (var name in new[] { "EditorShowKnockMatrixLabel", "EditorShowWeaponMatrixLabel", "EditorShowVitalSignsLabel", "EditorShowKnockMatrixSwitch", "EditorShowWeaponMatrixSwitch", "EditorShowVitalSignsSwitch" })
                    GetControl<VisualElement>(name)?.SetValue(IsVisibleProperty, true);
                GetControl<Switch>("EditorShowKnockMatrixSwitch")?.SetValue(Switch.IsToggledProperty, true);
                GetControl<Switch>("EditorShowWeaponMatrixSwitch")?.SetValue(Switch.IsToggledProperty, true);
                GetControl<Switch>("EditorShowVitalSignsSwitch")?.SetValue(Switch.IsToggledProperty, true);
                GetControl<WebView>("BrowserView")?.SetValue(WebView.SourceProperty, "http://localhost:5209/");

                ClearSelection();
                var parentSeason = _seasonItems?.FirstOrDefault(season => season.Sessions.Contains(currentSession));
                if (parentSeason != null)
                {
                    parentSeason.IsExpanded = true;
                    currentSession.IsExpanded = true;
                }
            }
            catch (Exception ex)
            {
                await DisplayAlert("Add Match", $"Unable to open the Add Match editor: {ex.Message}", "OK");
            }
        }
        private string? _connectionString;
        private System.Collections.ObjectModel.ObservableCollection<PUBGCustomStats.Desktop.ViewModels.SeasonItem>? _seasonItems;
        private System.Collections.ObjectModel.ObservableCollection<PUBGCustomStats.Desktop.ViewModels.MatchImportItem> _matchImportItems = new();
        private Guid? _matchImportSessionGuid;
        private PUBGCustomStats.Desktop.ViewModels.SeasonItem? _selectedSeason;
        private PUBGCustomStats.Desktop.ViewModels.SessionItem? _selectedSession;
        private PUBGCustomStats.Desktop.ViewModels.MatchItem? _selectedMatch;
        private Guid? _sessionCreationSeasonGuid;
        private Guid? _matchCreationSessionGuid;

        public MainPage()
        {
            InitializeComponent();
            // ensure browser entry shows initial URL and load it
            var urlEntry = GetControl<Entry>("BrowserUrlEntry");
            var browser = GetControl<WebView>("BrowserView");
            if (urlEntry != null && string.IsNullOrWhiteSpace(urlEntry.Text))
                urlEntry.Text = "http://localhost:5209/";
            browser?.Source = urlEntry?.Text ?? "http://localhost:5209/";

            LoadSeasons();
        }

        private void OnBrowserNavigating(object? sender, Microsoft.Maui.Controls.WebNavigatingEventArgs e)
        {
            var status = GetControl<Label>("BrowserStatusLabel");
            if (status != null)
            {
                status.Text = "Loading...";
                status.IsVisible = true;
            }
        }

        private void OnBrowserNavigated(object? sender, Microsoft.Maui.Controls.WebNavigatedEventArgs e)
        {
            var status = GetControl<Label>("BrowserStatusLabel");
            if (status == null)
                return;

            if (e.Result == WebNavigationResult.Success)
            {
                status.IsVisible = false;
                // Update the URL entry to reflect the loaded URL
                var browser = GetControl<WebView>("BrowserView");
                var urlEntry = GetControl<Entry>("BrowserUrlEntry");

                if (urlEntry != null)
                {
                    urlEntry.Text = e.Url;
                }

            }
            else
            {
                status.Text = $"Failed to load: {e.Result}";
                status.IsVisible = true;
            }
        }

        protected override void OnAppearing()
        {
            base.OnAppearing();

            // Ensure the URL entry shows the current browser URL when the page appears
            var browser = GetControl<WebView>("BrowserView");
            var urlEntry = GetControl<Entry>("BrowserUrlEntry");
            if (browser != null && urlEntry != null)
            {
                if (browser.Source is Microsoft.Maui.Controls.UrlWebViewSource urlSource)
                    urlEntry.Text = urlSource.Url;
                else
                    urlEntry.Text = browser.Source?.ToString();
            }
        }

        private void LoadSeasons()
        {
            try
            {
                var appSettingsPath = System.IO.Path.Combine(AppContext.BaseDirectory, "appsettings.json");
                if (!System.IO.File.Exists(appSettingsPath))
                {
                    DisplayAlert("Error", $"App settings not found at {appSettingsPath}", "OK");
                    return;
                }
                var json = System.IO.File.ReadAllText(appSettingsPath);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (!root.TryGetProperty("ConnectionStrings", out var conn))
                {
                    DisplayAlert("Error", "Connection string not found in app settings", "OK");
                    return;
                }
                if (!conn.TryGetProperty("PUBGCustomStatsContext", out var cs))
                {
                    DisplayAlert("Error", "PUBGCustomStatsContext connection string not found", "OK");
                    return;
                }

                var connectionString = cs.GetString() ?? string.Empty;

                // Special case for macos
#if MACCATALYST || MACOS
                string appSupport = Foundation.NSFileManager.DefaultManager.GetUrls(
                Foundation.NSSearchPathDirectory.ApplicationSupportDirectory,
                Foundation.NSSearchPathDomain.User)[0].Path;

                // Remove Containers/com.companyname.pubgcustomstats.desktop/Data/Library from the path
                //appSupport = appSupport.Replace("Containers/com.companyname.pubgcustomstats.desktop/Data/Library/", "");
                connectionString = connectionString.Replace("{AppDataPath}", appSupport);
#else
    connectionString = connectionString.Replace("{AppDataPath}", Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
#endif

                var optionsBuilder = new DbContextOptionsBuilder<PUBGCustomStatsContext>();
                optionsBuilder.UseSqlite(connectionString);

                var options = optionsBuilder.Options;

                var seasonLogic = new Season(options);
                var sessionLogic = new Session(options);
                var matchLogic = new PUBGCustomStats.Logic.Match(options, CreateIntegrationService(options));

                var seasons = seasonLogic.ListSeasons();
                
                var seasonItems = new System.Collections.ObjectModel.ObservableCollection<PUBGCustomStats.Desktop.ViewModels.SeasonItem>();
                foreach (var s in seasons)
                {
                    var seasonItem = new PUBGCustomStats.Desktop.ViewModels.SeasonItem { Season = s };

                    var rawSessions = sessionLogic.ListSessions(s.SeasonGuid)
                        .OrderByDescending(x => x.StartDateTime ?? DateTime.MinValue)
                        .ToList();

                    foreach (var sess in rawSessions)
                    {
                        var sessionItem = new PUBGCustomStats.Desktop.ViewModels.SessionItem { Session = sess };

                        var matches = matchLogic.ListMatches(sess.SessionGuid)
                            .OrderByDescending(match => match.StartTime ?? DateTime.MinValue);
                        foreach (var m in matches)
                        {
                            var display = string.IsNullOrWhiteSpace(m.MatchName) ? "untitled" : m.MatchName;
                            sessionItem.Matches.Add(new PUBGCustomStats.Desktop.ViewModels.MatchItem { Match = m, Display = display });
                        }

                        sessionItem.Display = (sess.StartDateTime.HasValue ? sess.StartDateTime.Value.ToString("yyyy-MM-dd HH:mm") : "");

                        seasonItem.Sessions.Add(sessionItem);
                    }

                    seasonItems.Add(seasonItem);
                }

                // store connection and season items for later
                _connectionString = connectionString;
                _seasonItems = seasonItems;
                // expand first season and its first session by default
                if (_seasonItems != null && _seasonItems.Count > 0)
                {
                    _seasonItems[0].IsExpanded = true;
                    if (_seasonItems[0].Sessions != null && _seasonItems[0].Sessions.Count > 0)
                    {
                        _seasonItems[0].Sessions[0].IsExpanded = true;
                    }
                }

                SeasonsView.ItemsSource = _seasonItems;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to load seasons: {ex.Message}");
                DisplayAlert("Error", $"Failed to load seasons: {ex}", "OK");
            }
        }

        private void OnSeasonTapped(object sender, EventArgs e)
        {
            if (sender is Label lbl && lbl.BindingContext is PUBGCustomStats.Desktop.ViewModels.SeasonItem item)
            {
                ShowEditorPanel();
                GetControl<Button>("DeleteMatchButton")?.SetValue(IsVisibleProperty, false);
                _sessionCreationSeasonGuid = null;
                _matchCreationSessionGuid = null;
                GetControl<Label>("EditorMatchGuidLabel")?.SetValue(IsVisibleProperty, false);
                GetControl<Entry>("EditorMatchGuidEntry")?.SetValue(IsVisibleProperty, false);
                // Show editor for the season (do not toggle expand/collapse here).
                _selectedSeason = item;
                _selectedSession = null;
                _selectedMatch = null;

                var heading = GetControl<Label>("EditorHeadingLabel");
                var nameEntry = GetControl<Entry>("EditorNameEntry");
                var dateEntry = GetControl<Entry>("EditorDateEntry");
                var dateLabel = GetControl<Label>("EditorDateLabel");
                var doNotCount = GetControl<Switch>("EditorDoNotCountSwitch");
                HideMatchDisplaySettings();
                var browser = GetControl<WebView>("BrowserView");

                heading?.Text = "Season Editor";
                nameEntry?.Text = item.Season.SeasonName;
                // For seasons: show editable date entry (empty) and hide read-only date label
                dateEntry?.Text = string.Empty;
                if (dateEntry != null) dateEntry.IsVisible = true;
                if (dateLabel != null) dateLabel.IsVisible = false;
                // Show switch to set season-level DoNotCount
                var doNotCountLabel = GetControl<Label>("EditorDoNotCountLabel");
                if (doNotCountLabel != null)
                {
                    doNotCountLabel.Text = "Do Not Count:";
                    doNotCountLabel.IsVisible = true;
                }
                if (doNotCount != null)
                {
                    doNotCount.IsVisible = true;
                    doNotCount.IsToggled = item.Season.DoNotCount;
                }
                var mapNameLabel = GetControl<Label>("EditorMapNameLabel");
                var mapLabel = GetControl<Label>("EditorMapLabel");
                if (mapNameLabel != null)
                {
                    mapNameLabel.IsVisible = false;
                }
                if (mapLabel != null)
                {
                    mapLabel.Text = string.Empty;
                    mapLabel.IsVisible = false;
                }
                browser?.Source = "http://localhost:5209/";

                // update selection state so UI can reflect it via bindings
                ClearSelection();
                item.IsSelected = true;
            }
        }

        // Clear selection flags on all view model items
        private void ClearSelection()
        {
            if (_seasonItems == null)
                return;

            foreach (var s in _seasonItems)
            {
                s.IsSelected = false;
                if (s.Sessions == null)
                    continue;
                foreach (var sess in s.Sessions)
                {
                    sess.IsSelected = false;
                    if (sess.Matches == null)
                        continue;
                    foreach (var m in sess.Matches)
                        m.IsSelected = false;
                }
            }
        }

        private void OnSessionTapped(object sender, EventArgs e)
        {
            // sender may be the Label or the containing layout (VerticalStackLayout) depending on where the TapGestureRecognizer is placed.
            object? bindingContext = null;
            if (sender is Microsoft.Maui.Controls.Element el)
                bindingContext = el.BindingContext;
            else if (sender is Microsoft.Maui.Controls.BindableObject bo)
                bindingContext = bo.BindingContext;

            if (bindingContext is PUBGCustomStats.Desktop.ViewModels.SessionItem item)
            {
                ShowEditorPanel();
                GetControl<Button>("DeleteMatchButton")?.SetValue(IsVisibleProperty, false);
                _sessionCreationSeasonGuid = null;
                _matchCreationSessionGuid = null;
                GetControl<Label>("EditorMatchGuidLabel")?.SetValue(IsVisibleProperty, false);
                GetControl<Entry>("EditorMatchGuidEntry")?.SetValue(IsVisibleProperty, false);
                // Show editor for the session (do not toggle expand/collapse here).
                _selectedSeason = null;
                _selectedSession = item;
                _selectedMatch = null;

                var heading = GetControl<Label>("EditorHeadingLabel");
                var nameEntry = GetControl<Entry>("EditorNameEntry");
                var dateEntry = GetControl<Entry>("EditorDateEntry");
                var dateLabel = GetControl<Label>("EditorDateLabel");
                var doNotCount = GetControl<Switch>("EditorDoNotCountSwitch");
                HideMatchDisplaySettings();
                var browser = GetControl<WebView>("BrowserView");

                heading?.Text = "Session Editor";
                nameEntry?.Text = item.Session.SessionName;
                // For sessions: show editable date entry and hide read-only date label
                dateEntry?.Text = item.Session.StartDateTime.HasValue ? item.Session.StartDateTime.Value.ToString("yyyy-MM-dd HH:mm") : string.Empty;
                if (dateEntry != null) dateEntry.IsVisible = true;
                if (dateLabel != null) dateLabel.IsVisible = false;
                // hide DoNotCount controls for sessions
                var doNotCountLabel = GetControl<Label>("EditorDoNotCountLabel");
                if (doNotCountLabel != null) doNotCountLabel.IsVisible = false;
                if (doNotCount != null) doNotCount.IsVisible = false;
                var mapNameLabel = GetControl<Label>("EditorMapNameLabel");
                var mapLabel = GetControl<Label>("EditorMapLabel");
                if (mapNameLabel != null)
                {
                    mapNameLabel.IsVisible = false;
                }
                if (mapLabel != null)
                {
                    mapLabel.Text = string.Empty;
                    mapLabel.IsVisible = false;
                }
                if (browser != null)
                {
                    var guid = item.Session.SessionGuid.ToString();
                    browser.Source = $"http://localhost:5209/session?sessionGuid={Uri.EscapeDataString(guid)}";
                }

                // update selection state so UI can reflect it via bindings
                ClearSelection();
                item.IsSelected = true;
            }
        }

        // Expand/collapse handlers moved to explicit buttons so Name label only opens editor
        private void OnSeasonExpandClicked(object? sender, EventArgs e)
        {
            if (sender is Button btn && btn.BindingContext is PUBGCustomStats.Desktop.ViewModels.SeasonItem item)
            {
                item.IsExpanded = true;
                // IsExpanded is data-bound and will update the UI via INotifyPropertyChanged
            }
        }

        private void OnSeasonCollapseClicked(object? sender, EventArgs e)
        {
            if (sender is Button btn && btn.BindingContext is PUBGCustomStats.Desktop.ViewModels.SeasonItem item)
            {
                item.IsExpanded = false;
                // IsExpanded is data-bound and will update the UI via INotifyPropertyChanged
            }
        }

        private void OnSessionExpandClicked(object? sender, EventArgs e)
        {
            if (sender is Button btn && btn.BindingContext is PUBGCustomStats.Desktop.ViewModels.SessionItem item)
            {
                item.IsExpanded = true;
                // IsExpanded is data-bound and will update the UI via INotifyPropertyChanged
            }
        }

        private void OnSessionCollapseClicked(object? sender, EventArgs e)
        {
            if (sender is Button btn && btn.BindingContext is PUBGCustomStats.Desktop.ViewModels.SessionItem item)
            {
                item.IsExpanded = false;
                // IsExpanded is data-bound and will update the UI via INotifyPropertyChanged
            }
        }

        private async void OnDeleteMatchClicked(object? sender, EventArgs e)
        {
            if (_selectedMatch == null)
                return;

            var confirm = await DisplayAlert(
                "Delete Match",
                $"Delete match '{_selectedMatch.Display}'? This will also remove its stored match statistics and timeline data.",
                "Delete",
                "Cancel");
            if (!confirm)
                return;

            try
            {
                if (string.IsNullOrWhiteSpace(_connectionString))
                    throw new InvalidOperationException("The database connection is not available.");

                var optionsBuilder = new DbContextOptionsBuilder<PUBGCustomStatsContext>();
                optionsBuilder.UseSqlite(_connectionString);
                var matchGuid = _selectedMatch.Match.MatchGuid;
                var matchLogic = new PUBGCustomStats.Logic.Match(optionsBuilder.Options, CreateIntegrationService(optionsBuilder.Options));
                var deleted = await RunWithConsoleOutputAsync("Deleting match...", () =>
                {
                    Console.WriteLine($"Deleting match {matchGuid} and related statistics...");
                    var result = matchLogic.DeleteMatch(matchGuid);
                    Console.WriteLine(result ? $"Finished deleting match {matchGuid}." : $"Match {matchGuid} was not found.");
                    return result;
                });
                if (!deleted)
                {
                    await DisplayAlert("Delete Match", "The match could not be found.", "OK");
                    return;
                }

                _selectedMatch = null;
                GetControl<Button>("DeleteMatchButton")?.SetValue(IsVisibleProperty, false);
                LoadSeasons();
                ClearSelection();
                GetControl<Label>("EditorHeadingLabel")?.SetValue(Label.TextProperty, "Editor");
                GetControl<Entry>("EditorNameEntry")?.SetValue(Entry.TextProperty, string.Empty);
                GetControl<WebView>("BrowserView")?.SetValue(WebView.SourceProperty, "http://localhost:5209/");
            }
            catch (Exception ex)
            {
                await DisplayAlert("Delete Match", $"Failed to delete match: {ex.Message}", "OK");
            }
        }

        private void OnMatchTapped(object sender, EventArgs e)
        {
            if (sender is Label lbl && lbl.BindingContext is PUBGCustomStats.Desktop.ViewModels.MatchItem item)
            {
                ShowEditorPanel();
                _sessionCreationSeasonGuid = null;
                _matchCreationSessionGuid = null;
                _selectedSeason = null;
                _selectedSession = null;
                _selectedMatch = item;
                GetControl<Button>("DeleteMatchButton")?.SetValue(IsVisibleProperty, true);

                // update selection state in the view models instead of forcing a full CollectionView reload
                ClearSelection();
                item.IsSelected = true;
                // mark parent session and season selected/expanded so the tree shows context
                if (_seasonItems != null)
                {
                    foreach (var s in _seasonItems)
                    {
                        var parentSession = s.Sessions.FirstOrDefault(ss => ss.Matches.Contains(item));
                        if (parentSession != null)
                        {
                            parentSession.IsSelected = true;
                            parentSession.IsExpanded = true;
                            s.IsSelected = true;
                            s.IsExpanded = true;
                            break;
                        }
                    }
                }

                var heading = GetControl<Label>("EditorHeadingLabel");
                var nameEntry = GetControl<Entry>("EditorNameEntry");
                var dateEntry = GetControl<Entry>("EditorDateEntry");
                var dateLabel = GetControl<Label>("EditorDateLabel");
                var doNotCount = GetControl<Switch>("EditorDoNotCountSwitch");
                var showKnockMatrix = GetControl<Switch>("EditorShowKnockMatrixSwitch");
                var showWeaponMatrix = GetControl<Switch>("EditorShowWeaponMatrixSwitch");
                var showVitalSigns = GetControl<Switch>("EditorShowVitalSignsSwitch");
                var browser = GetControl<WebView>("BrowserView");

                heading?.Text = "Match Editor";
                nameEntry?.Text = item.Match.MatchName;
                // For matches: display read-only local time and hide editable entry
                if (dateLabel != null)
                {
                    dateLabel.Text = item.Match.StartTime.HasValue ? item.Match.StartTime.Value.ToLocalTime().ToString("g") : string.Empty;
                    dateLabel.IsVisible = true;
                }
                if (dateEntry != null)
                {
                    dateEntry.IsVisible = false;
                }
                GetControl<Label>("EditorMatchGuidLabel")?.SetValue(IsVisibleProperty, false);
                GetControl<Entry>("EditorMatchGuidEntry")?.SetValue(IsVisibleProperty, false);
                doNotCount?.IsVisible = true;
                doNotCount?.IsToggled = item.Match.DoNotCount.GetValueOrDefault(false);
                ShowMatchDisplaySettings(item.Match);
                showKnockMatrix?.IsToggled = item.Match.ShowKnockMatrix.GetValueOrDefault(true);
                showWeaponMatrix?.IsToggled = item.Match.ShowWeaponMatrix.GetValueOrDefault(true);
                showVitalSigns?.IsToggled = item.Match.ShowVitalSigns.GetValueOrDefault(true);
                // Ensure the DoNotCount label is visible for matches
                var doNotCountLabel = GetControl<Label>("EditorDoNotCountLabel");
                if (doNotCountLabel != null)
                {
                    doNotCountLabel.Text = "Do Not Count:";
                    doNotCountLabel.IsVisible = true;
                }
                browser?.Source = "http://localhost:5209/";
                var mapNameLabel = GetControl<Label>("EditorMapNameLabel");
                var mapLabel = GetControl<Label>("EditorMapLabel");
                if (mapLabel != null)
                {
                    mapLabel.Text = item.Match.Map ?? string.Empty;
                    mapLabel.IsVisible = true;
                }
                if (mapNameLabel != null)
                {
                    mapNameLabel.IsVisible = true;
                }
                // Navigate browser to the match page for the selected match
                if (browser != null)
                {
                    var guid = item.Match.MatchGuid.ToString();
                    browser.Source = $"http://localhost:5209/match?matchGuid={Uri.EscapeDataString(guid)}";
                }
            }
        }

        private async void OnEditorSaveClicked(object sender, EventArgs e)
        {
            try
            {
                if (string.IsNullOrEmpty(_connectionString))
                    return;

                var optionsBuilder = new DbContextOptionsBuilder<PUBGCustomStatsContext>();
                optionsBuilder.UseSqlite(_connectionString);
                var options = optionsBuilder.Options;

                var seasonLogic = new Season(options);
                var sessionLogic = new Session(options);
                var apiKey = new Config(options).GetAPIKey();
                var matchLogic = new PUBGCustomStats.Logic.Match(options, new PUBGCustomStats.Integration.IntegrationService(apiKey ?? string.Empty));

                var nameEntry = GetControl<Entry>("EditorNameEntry");
                var dateEntry = GetControl<Entry>("EditorDateEntry");
                var doNotCount = GetControl<Switch>("EditorDoNotCountSwitch");

                if (_matchCreationSessionGuid.HasValue)
                {
                    if (string.IsNullOrWhiteSpace(apiKey))
                    {
                        await DisplayAlert("Add Match", "PUBG API key is not configured. Set the API key before adding a match.", "OK");
                        return;
                    }

                    var matchGuidText = GetControl<Entry>("EditorMatchGuidEntry")?.Text?.Trim();
                    if (!Guid.TryParse(matchGuidText, out var matchGuid) || matchGuid == Guid.Empty)
                    {
                        await DisplayAlert("Add Match", "Enter a valid match GUID.", "OK");
                        return;
                    }

                    if (matchLogic.DbContext.Matches.Any(match => match.MatchGuid == matchGuid))
                    {
                        await DisplayAlert("Add Match", "A match with this GUID already exists.", "OK");
                        return;
                    }

                    var matchName = nameEntry?.Text?.Trim();
                    var sessionGuid = _matchCreationSessionGuid.Value;
                    var includeMatch = !(doNotCount?.IsToggled ?? false);
                    var showKnockMatrix = GetControl<Switch>("EditorShowKnockMatrixSwitch")?.IsToggled ?? true;
                    var showWeaponMatrix = GetControl<Switch>("EditorShowWeaponMatrixSwitch")?.IsToggled ?? true;
                    var showVitalSigns = GetControl<Switch>("EditorShowVitalSignsSwitch")?.IsToggled ?? true;
                    await RunWithConsoleOutputAsync("Adding match...", () =>
                    {
                        Console.WriteLine($"Adding match {matchGuid} to session {sessionGuid}...");
                        matchLogic.AddMatch(matchGuid, sessionGuid, string.IsNullOrWhiteSpace(matchName) ? null : matchName);
                        matchLogic.IncludeExcludeMatch(matchGuid, includeMatch);
                        matchLogic.SetDisplaySettings(matchGuid, showKnockMatrix, showWeaponMatrix, showVitalSigns);
                        Console.WriteLine($"Finished adding match {matchGuid}.");
                        return true;
                    });
                    _matchCreationSessionGuid = null;
                }
                else if (_sessionCreationSeasonGuid.HasValue)
                {
                    var newName = nameEntry?.Text?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(newName))
                    {
                        await DisplayAlert("Add Session", "Enter a session name.", "OK");
                        return;
                    }

                    if (!DateTime.TryParse(dateEntry?.Text, out var newDate))
                    {
                        await DisplayAlert("Add Session", "Enter a valid session date and time.", "OK");
                        return;
                    }

                    sessionLogic.CreateSession(newName, newDate, _sessionCreationSeasonGuid.Value);
                    _sessionCreationSeasonGuid = null;
                }
                else if (_selectedSeason != null)
                {
                    var newName = nameEntry?.Text ?? string.Empty;
                    seasonLogic.EditSeason(_selectedSeason.Season.SeasonGuid, newName);
                    // If the season DoNotCount switch is visible, persist the season-level DoNotCount flag
                    var doNotCountSwitch = GetControl<Switch>("EditorDoNotCountSwitch");
                    var toggled = doNotCountSwitch?.IsToggled ?? false;
                    if (doNotCountSwitch != null && doNotCountSwitch.IsVisible)
                    {
                        var seasonEntity = seasonLogic.DbContext.Seasons.FirstOrDefault(s => s.SeasonGuid == _selectedSeason.Season.SeasonGuid);
                        if (seasonEntity != null)
                        {
                            seasonEntity.DoNotCount = toggled;
                            seasonLogic.DbContext.SaveChanges();
                        }
                    }
                }
                else if (_selectedSession != null)
                {
                    var newName = nameEntry?.Text ?? string.Empty;
                    DateTime newDate = _selectedSession.Session.StartDateTime.GetValueOrDefault();
                    if (!string.IsNullOrWhiteSpace(dateEntry?.Text))
                    {
                        DateTime.TryParse(dateEntry.Text, out newDate);
                    }
                    sessionLogic.EditSession(_selectedSession.Session.SessionGuid, newName, newDate);
                }
                else if (_selectedMatch != null)
                {
                    var newName = nameEntry?.Text ?? string.Empty;
                    matchLogic.EditMatch(_selectedMatch.Match.MatchGuid, newName);
                    // set DoNotCount based on switch
                    var toggled = doNotCount?.IsToggled ?? false;
                    matchLogic.IncludeExcludeMatch(_selectedMatch.Match.MatchGuid, !toggled);
                    matchLogic.SetDisplaySettings(
                        _selectedMatch.Match.MatchGuid,
                        GetControl<Switch>("EditorShowKnockMatrixSwitch")?.IsToggled ?? true,
                        GetControl<Switch>("EditorShowWeaponMatrixSwitch")?.IsToggled ?? true,
                        GetControl<Switch>("EditorShowVitalSignsSwitch")?.IsToggled ?? true);
                }

                // refresh
                LoadSeasons();
                // LoadSeasons sets the ItemsSource; use model notifications rather than forcing a reload
                ClearSelection();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to save edits: {ex.Message}");
                await DisplayAlert("Error", $"Failed to save: {ex.Message}", "OK");
            }
        }

        private PUBGCustomStats.Integration.IntegrationService CreateIntegrationService(DbContextOptions<PUBGCustomStatsContext> options)
        {
            var apiKey = new Config(options).GetAPIKey();
            return new PUBGCustomStats.Integration.IntegrationService(apiKey ?? string.Empty);
        }

        private async Task<T> RunWithConsoleOutputAsync<T>(string operationName, Func<T> operation)
        {
            var progressPanel = GetControl<Border>("OperationProgressPanel");
            var progressLabel = GetControl<Label>("OperationProgressLabel");
            var progressIndicator = GetControl<ActivityIndicator>("OperationProgressIndicator");
            var consoleOutput = GetControl<Editor>("OperationConsoleOutput");

            if (consoleOutput != null)
                consoleOutput.Text = string.Empty;
            if (progressLabel != null)
                progressLabel.Text = operationName;
            if (progressPanel != null)
                progressPanel.IsVisible = true;
            if (progressIndicator != null)
                progressIndicator.IsRunning = true;

            await ConsoleOutputLock.WaitAsync();
            var originalOutput = Console.Out;
            try
            {
                Console.SetOut(new UiConsoleWriter(text => MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (consoleOutput == null)
                        return;

                    consoleOutput.Text += text;
                    consoleOutput.CursorPosition = consoleOutput.Text.Length;
                })));

                return await Task.Run(operation);
            }
            finally
            {
                Console.SetOut(originalOutput);
                ConsoleOutputLock.Release();
                if (progressIndicator != null)
                    progressIndicator.IsRunning = false;
                if (progressPanel != null)
                    progressPanel.IsVisible = false;
            }
        }

        private sealed class UiConsoleWriter : System.IO.TextWriter
        {
            private readonly Action<string> _writeToUi;

            public UiConsoleWriter(Action<string> writeToUi)
            {
                _writeToUi = writeToUi;
            }

            public override Encoding Encoding => Encoding.UTF8;

            public override void Write(string? value)
            {
                if (!string.IsNullOrEmpty(value))
                    _writeToUi(value);
            }

            public override void Write(char value) => _writeToUi(value.ToString());

            public override void WriteLine(string? value) => _writeToUi((value ?? string.Empty) + NewLine);
        }

        private void HideMatchDisplaySettings()
        {
            foreach (var name in new[] { "EditorShowKnockMatrixLabel", "EditorShowKnockMatrixSwitch", "EditorShowWeaponMatrixLabel", "EditorShowWeaponMatrixSwitch", "EditorShowVitalSignsLabel", "EditorShowVitalSignsSwitch" })
            {
                if (GetControl<VisualElement>(name) is { } control)
                    control.IsVisible = false;
            }
        }

        private void ShowMatchDisplaySettings(PUBGCustomStats.Data.Models.Match match)
        {
            foreach (var name in new[] { "EditorShowKnockMatrixLabel", "EditorShowKnockMatrixSwitch", "EditorShowWeaponMatrixLabel", "EditorShowWeaponMatrixSwitch", "EditorShowVitalSignsLabel", "EditorShowVitalSignsSwitch" })
            {
                if (GetControl<VisualElement>(name) is { } control)
                    control.IsVisible = true;
            }
        }
    }
}
