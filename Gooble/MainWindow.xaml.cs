using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Gooble
{
    public partial class MainWindow : Window
    {
        private static readonly Uri HomePage = new Uri("https://www.google.com/");
        private readonly string bookmarksPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Gooble", "bookmarks.txt");
        private readonly List<string> bookmarks = new List<string>();
        private readonly Dictionary<string, SolidColorBrush> lightPalette = new Dictionary<string, SolidColorBrush>();
        private bool darkMode;
        private bool updatingAddress;
        private bool editingAddress;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        private BrowserTab ActiveTab => Tabs.SelectedItem as BrowserTab;
        private CoreWebView2 ActivePage => ActiveTab?.View.CoreWebView2;

        public MainWindow()
        {
            InitializeComponent();
            LoadBookmarks();
            UpdateThemeButton();
            var home = AddTab(HomePage);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => StartTab(home)));
        }

        private BrowserTab AddTab(Uri address)
        {
            var tab = new BrowserTab { Address = address, IsLoading = true };
            tab.View.Visibility = Visibility.Collapsed;
            PageHost.Children.Add(tab.View);
            Tabs.Items.Add(tab);
            Tabs.SelectedItem = tab;
            return tab;
        }

        private void OpenTab(Uri address) => StartTab(AddTab(address));

        private async void StartTab(BrowserTab tab)
        {
            if (tab.IsClosed)
                return;

            var page = await InitializeTabAsync(tab);
            if (page != null && tab.Address != null)
                page.Navigate(tab.Address.AbsoluteUri);
        }

        private async Task<CoreWebView2> InitializeTabAsync(BrowserTab tab)
        {
            try
            {
                await tab.View.EnsureCoreWebView2Async();
                if (tab.IsClosed)
                    return null;

                var page = tab.View.CoreWebView2;
                SetPageTheme(page);
                page.DocumentTitleChanged += (sender, args) =>
                {
                    var title = page.DocumentTitle?.Trim();
                    tab.Title = string.IsNullOrEmpty(title) ? tab.Address?.Host ?? "New tab" : title;
                };
                page.SourceChanged += (sender, args) =>
                {
                    tab.Address = Uri.TryCreate(page.Source, UriKind.Absolute, out Uri address) ? address : null;
                    UpdateToolbarFor(tab);
                };
                page.HistoryChanged += (sender, args) => UpdateToolbarFor(tab);
                page.NavigationStarting += (sender, args) =>
                {
                    tab.NavigationId = args.NavigationId;
                    tab.IsLoading = true;
                    tab.Status = null;
                    UpdateToolbarFor(tab);
                };
                page.NavigationCompleted += (sender, args) =>
                {
                    if (tab.NavigationId != args.NavigationId)
                        return;

                    tab.IsLoading = false;
                    if (!args.IsSuccess && args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                        tab.Status = "The page couldn’t be loaded. Check the address or try reloading.";
                    UpdateToolbarFor(tab);
                };
                page.NewWindowRequested += (sender, args) => OpenRequestedTab(args);
                UpdateToolbarFor(tab);
                return page;
            }
            catch (Exception ex) when (ex is InvalidOperationException ||
                                       ex is COMException ||
                                       ex is WebView2RuntimeNotFoundException)
            {
                System.Diagnostics.Trace.TraceError("WebView2 initialization failed: {0}", ex);
                if (!tab.IsClosed)
                {
                    tab.IsLoading = false;
                    tab.Status = ex is WebView2RuntimeNotFoundException
                        ? "Gooble needs the Microsoft Edge WebView2 Runtime to open pages."
                        : "The browser tab couldn’t start. Try opening a new tab.";
                    UpdateToolbarFor(tab);
                }
                return null;
            }
        }

        private async void OpenRequestedTab(CoreWebView2NewWindowRequestedEventArgs args)
        {
            if (!args.IsUserInitiated)
                return;

            using (var deferral = args.GetDeferral())
            {
                var tab = AddTab(null);
                var page = await InitializeTabAsync(tab);
                args.Handled = true;
                if (page != null)
                    args.NewWindow = page;
            }
        }

        private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            foreach (BrowserTab tab in e.RemovedItems)
                tab.View.Visibility = Visibility.Collapsed;

            var selected = ActiveTab;
            if (selected != null)
            {
                selected.View.Visibility = Visibility.Visible;
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    if (selected == ActiveTab)
                        Tabs.ScrollIntoView(selected);
                }));
            }

            editingAddress = false;
            UpdateToolbar();
        }

        private void Tabs_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            var scroll = Tabs.Template.FindName("TabScroller", Tabs) as ScrollViewer;
            if (scroll?.ScrollableWidth > 0)
            {
                scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta);
                e.Handled = true;
            }
        }

        private void Tabs_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Middle &&
                ItemsControl.ContainerFromElement(Tabs, e.OriginalSource as DependencyObject) is ListBoxItem item &&
                item.Content is BrowserTab tab)
            {
                CloseTab(tab);
                e.Handled = true;
            }
        }

        private void NewTabButton_Click(object sender, RoutedEventArgs e) => NewTab();

        private void NewTab()
        {
            OpenTab(HomePage);
            FocusAddress();
        }

        private void CloseTabButton_Click(object sender, RoutedEventArgs e)
        {
            if (((Button)sender).DataContext is BrowserTab tab)
                CloseTab(tab);
        }

        private void CloseTab(BrowserTab tab)
        {
            if (tab == null)
                return;

            if (tab == ActiveTab)
            {
                int index = Tabs.SelectedIndex;
                if (Tabs.Items.Count == 1)
                    OpenTab(HomePage);
                else
                    Tabs.SelectedIndex = index == Tabs.Items.Count - 1 ? index - 1 : index + 1;
            }

            Tabs.Items.Remove(tab);
            PageHost.Children.Remove(tab.View);
            tab.Dispose();
        }

        protected override void OnClosed(EventArgs e)
        {
            foreach (BrowserTab tab in Tabs.Items)
                tab.Dispose();
            base.OnClosed(e);
        }

        private void UpdateToolbarFor(BrowserTab tab)
        {
            if (tab == ActiveTab)
                UpdateToolbar();
        }

        private void UpdateToolbar()
        {
            var tab = ActiveTab;
            var page = ActivePage;
            if (!editingAddress)
                ShowCurrentAddress();

            BackButton.IsEnabled = page?.CanGoBack == true;
            ForwardButton.IsEnabled = page?.CanGoForward == true;
            ReloadButton.IsEnabled = page != null;

            bool loading = tab?.IsLoading == true;
            SetButtonLabel(ReloadButton, loading ? "\uE71A" : "\uE72C", loading ? "Stop (Esc)" : "Reload (Ctrl+R)");
            LoadingBar.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
            StatusText.Text = tab?.Status ?? "";
            StatusText.Visibility = StatusText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

            string address = GetBookmarkAddress();
            bool saved = address != null && bookmarks.Contains(address);
            BookmarkButton.IsEnabled = address != null;
            BookmarkButton.Foreground = (Brush)FindResource(saved ? "AccentBrush" : "MutedBrush");
            SetButtonLabel(BookmarkButton, saved ? "\uE735" : "\uE734",
                saved ? "Remove bookmark (Ctrl+D)" : "Bookmark this page (Ctrl+D)");
        }

        private static void SetButtonLabel(Button button, string glyph, string label)
        {
            button.Content = glyph;
            button.ToolTip = label;
            AutomationProperties.SetName(button, label);
        }

        private void ShowCurrentAddress()
        {
            string address = ActiveTab?.Address?.AbsoluteUri ?? "";
            if (UrlBox.Text == address)
                return;

            updatingAddress = true;
            UrlBox.Text = address;
            updatingAddress = false;
            if (UrlBox.IsKeyboardFocused)
                UrlBox.SelectAll();
        }

        private void FocusAddress()
        {
            UrlBox.Focus();
            UrlBox.SelectAll();
        }

        private void UrlBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => UrlBox.SelectAll();

        private void UrlBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!updatingAddress && UrlBox.IsKeyboardFocused)
                editingAddress = true;
        }

        private void UrlBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter)
                return;

            string input = UrlBox.Text.Trim();
            if (input.Length > 0)
                Navigate(ResolveAddress(input));
            e.Handled = true;
        }

        private static Uri ResolveAddress(string input)
        {
            if (TryWebAddress(input, out Uri address))
                return address;

            if (input.IndexOfAny(new[] { ' ', '\t', '@' }) < 0 && !input.Contains("://") &&
                TryWebAddress("http://" + input, out address) &&
                (address.Host.Contains(".") || address.IsLoopback ||
                 address.HostNameType == UriHostNameType.IPv6))
            {
                return address.IsLoopback ? address : new Uri("https://" + input);
            }

            return new Uri("https://www.google.com/search?q=" + Uri.EscapeDataString(input));
        }

        private static bool TryWebAddress(string input, out Uri address)
        {
            return Uri.TryCreate(input, UriKind.Absolute, out address) &&
                   (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp);
        }

        private void Navigate(Uri address)
        {
            var tab = ActiveTab;
            if (tab == null)
                return;

            tab.Address = address;
            editingAddress = false;
            UpdateToolbar();
            if (ActivePage != null)
            {
                tab.View.Focus();
                ActivePage.Navigate(address.AbsoluteUri);
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e) => Navigate(HomePage);
        private void BackButton_Click(object sender, RoutedEventArgs e) => GoBack();
        private void ForwardButton_Click(object sender, RoutedEventArgs e) => GoForward();

        private void GoBack()
        {
            if (ActivePage?.CanGoBack == true)
                ActivePage.GoBack();
        }

        private void GoForward()
        {
            if (ActivePage?.CanGoForward == true)
                ActivePage.GoForward();
        }

        private void ReloadButton_Click(object sender, RoutedEventArgs e)
        {
            if (ActiveTab?.IsLoading == true)
                ActivePage?.Stop();
            else
                ActivePage?.Reload();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var modifiers = Keyboard.Modifiers;
            if (modifiers == ModifierKeys.Control && key == Key.L)
                FocusAddress();
            else if (modifiers == ModifierKeys.Control && key == Key.T)
                NewTab();
            else if (modifiers == ModifierKeys.Control && key == Key.W)
                CloseTab(ActiveTab);
            else if (modifiers == ModifierKeys.Control && key == Key.D)
                ToggleBookmark();
            else if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.O)
                ShowBookmarks();
            else if (key == Key.Tab && (modifiers == ModifierKeys.Control ||
                     modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) && Tabs.Items.Count > 1)
            {
                int direction = modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1;
                Tabs.SelectedIndex = (Tabs.SelectedIndex + direction + Tabs.Items.Count) % Tabs.Items.Count;
                ActiveTab?.View.Focus();
            }
            else if (modifiers == ModifierKeys.Alt && key == Key.Left)
                GoBack();
            else if (modifiers == ModifierKeys.Alt && key == Key.Right)
                GoForward();
            else if ((modifiers == ModifierKeys.Control && key == Key.R) ||
                     (modifiers == ModifierKeys.None && key == Key.F5))
                ActivePage?.Reload();
            else if (modifiers == ModifierKeys.None && key == Key.Escape && editingAddress && UrlBox.IsKeyboardFocused)
            {
                editingAddress = false;
                ShowCurrentAddress();
            }
            else if (modifiers == ModifierKeys.None && key == Key.Escape && ActiveTab?.IsLoading == true)
                ActivePage?.Stop();
            else
                return;

            e.Handled = true;
        }

        private void LoadBookmarks()
        {
            try
            {
                if (!File.Exists(bookmarksPath))
                    return;

                foreach (string line in File.ReadAllLines(bookmarksPath))
                {
                    if (TryWebAddress(line.Trim(), out Uri address) && !bookmarks.Contains(address.AbsoluteUri))
                        bookmarks.Add(address.AbsoluteUri);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "Bookmarks couldn’t be read. " + ex.Message, "Gooble");
            }
        }

        private bool ChangeBookmark(string address, bool remove)
        {
            var updated = new List<string>(bookmarks);
            if (remove)
                updated.Remove(address);
            else
                updated.Add(address);

            string temporaryPath = bookmarksPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(bookmarksPath));
                File.WriteAllLines(temporaryPath, updated);
                if (File.Exists(bookmarksPath))
                    File.Replace(temporaryPath, bookmarksPath, null);
                else
                    File.Move(temporaryPath, bookmarksPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                try { File.Delete(temporaryPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                MessageBox.Show(this, "Bookmarks couldn’t be saved. " + ex.Message, "Gooble");
                return false;
            }

            bookmarks.Clear();
            bookmarks.AddRange(updated);
            UpdateToolbar();
            return true;
        }

        private void BookmarkButton_Click(object sender, RoutedEventArgs e) => ToggleBookmark();
        private void ViewBookmarksButton_Click(object sender, RoutedEventArgs e) => ShowBookmarks();

        private void ToggleBookmark()
        {
            string address = GetBookmarkAddress();
            if (address != null)
                ChangeBookmark(address, bookmarks.Contains(address));
        }

        private string GetBookmarkAddress()
        {
            return TryWebAddress(ActiveTab?.Address?.AbsoluteUri, out Uri address) ? address.AbsoluteUri : null;
        }

        private void ShowBookmarks()
        {
            var dialog = new Window
            {
                Title = "Bookmarks",
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
                Width = 480,
                Height = 340,
                MinWidth = 320,
                MinHeight = 220,
                Background = Background,
                Foreground = Foreground
            };
            var list = new ListBox
            {
                Background = (Brush)FindResource("FieldBrush"),
                Foreground = Foreground,
                BorderBrush = (Brush)FindResource("LineBrush"),
                Padding = new Thickness(4)
            };
            AutomationProperties.SetName(list, "Saved pages");
            foreach (string bookmark in bookmarks)
                list.Items.Add(bookmark);

            var empty = new TextBlock
            {
                Text = "No bookmarks yet.",
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            var body = new Grid();
            body.Children.Add(list);
            body.Children.Add(empty);

            var open = new Button { Content = "Open", IsDefault = true, MinWidth = 76, Height = 30 };
            var remove = new Button { Content = "Remove", MinWidth = 76, Height = 30, Margin = new Thickness(0, 0, 8, 0) };
            void RefreshActions()
            {
                open.IsEnabled = remove.IsEnabled = list.SelectedItem != null;
                empty.Visibility = list.HasItems ? Visibility.Collapsed : Visibility.Visible;
            }
            void OpenSelected()
            {
                if (list.SelectedItem is string address)
                {
                    dialog.Close();
                    Navigate(new Uri(address));
                }
            }

            list.SelectionChanged += (sender, args) => RefreshActions();
            list.MouseDoubleClick += (sender, args) =>
            {
                if (ItemsControl.ContainerFromElement(list, args.OriginalSource as DependencyObject) is ListBoxItem)
                    OpenSelected();
            };
            open.Click += (sender, args) => OpenSelected();
            remove.Click += (sender, args) =>
            {
                if (list.SelectedItem is string address && ChangeBookmark(address, true))
                {
                    int index = list.SelectedIndex;
                    list.Items.RemoveAt(index);
                    list.SelectedIndex = Math.Min(index, list.Items.Count - 1);
                    RefreshActions();
                }
            };
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            actions.Children.Add(remove);
            actions.Children.Add(open);
            var layout = new DockPanel { Margin = new Thickness(14) };
            DockPanel.SetDock(actions, Dock.Bottom);
            layout.Children.Add(actions);
            layout.Children.Add(body);
            dialog.Content = layout;
            dialog.SourceInitialized += (sender, args) => ApplyTitleBarTheme(dialog);
            list.SelectedIndex = bookmarks.Count > 0 ? 0 : -1;
            RefreshActions();
            dialog.ShowDialog();
        }

        private void ThemeButton_Click(object sender, RoutedEventArgs e)
        {
            darkMode = !darkMode;
            SetThemeBrush("TabStripBrush", "#1C2025");
            SetThemeBrush("ToolbarBrush", "#262B31");
            SetThemeBrush("FieldBrush", "#1E2227");
            SetThemeBrush("TextBrush", "#F0F2F4");
            SetThemeBrush("MutedBrush", "#BAC4CE");
            SetThemeBrush("LineBrush", "#414952");
            SetThemeBrush("HoverBrush", "#343D46");
            SetThemeBrush("PressedBrush", "#404D57");
            SetThemeBrush("AccentBrush", "#8BC7D4");
            ApplyTitleBarTheme(this);
            UpdateThemeButton();
            foreach (BrowserTab tab in Tabs.Items)
            {
                if (tab.View.CoreWebView2 is CoreWebView2 page)
                    SetPageTheme(page);
            }
            UpdateToolbar();
        }

        private void SetThemeBrush(string key, string darkColor)
        {
            if (!lightPalette.ContainsKey(key))
                lightPalette.Add(key, (SolidColorBrush)Resources[key]);
            Resources[key] = darkMode
                ? new SolidColorBrush((Color)ColorConverter.ConvertFromString(darkColor))
                : lightPalette[key];
        }

        private void SetPageTheme(CoreWebView2 page)
        {
            page.Profile.PreferredColorScheme = darkMode
                ? CoreWebView2PreferredColorScheme.Dark
                : CoreWebView2PreferredColorScheme.Light;
        }

        private void ApplyTitleBarTheme(Window window)
        {
            const int useImmersiveDarkMode = 20;
            int enabled = darkMode ? 1 : 0;
            DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, useImmersiveDarkMode, ref enabled, sizeof(int));
        }

        private void UpdateThemeButton()
        {
            SetButtonLabel(ThemeButton, darkMode ? "\uE706" : "\uE708",
                darkMode ? "Switch to light theme" : "Switch to dark theme");
        }

        private sealed class BrowserTab : INotifyPropertyChanged, IDisposable
        {
            private string title = "New tab";

            public WebView2CompositionControl View { get; } = new WebView2CompositionControl();
            public Uri Address { get; set; }
            public ulong NavigationId { get; set; }
            public bool IsLoading { get; set; }
            public bool IsClosed { get; private set; }
            public string Status { get; set; }
            public string Title
            {
                get => title;
                set
                {
                    if (title == value)
                        return;
                    title = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;

            public void Dispose()
            {
                IsClosed = true;
                View.Dispose();
            }
        }
    }
}
