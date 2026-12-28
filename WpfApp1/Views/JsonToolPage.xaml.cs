using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WpfApp1.Controls;
using WpfApp1.Services;

namespace WpfApp1.Views
{
    public partial class JsonToolPage : Page
    {
        private readonly DispatcherTimer _debounceTimer = new();
        private readonly DispatcherTimer _searchDebounceTimer = new();
        private readonly DispatcherTimer _gridSearchDebounceTimer = new();
        private static readonly Brush BorderColor = MakeBrush("#E5E7EB");
        private static readonly Brush RowLineColor = MakeBrush("#F1F5F9");
        private static readonly Brush HeaderBg = MakeBrush("#F3F4F6");
        private static readonly Brush HeaderFg = MakeBrush("#6B7280");
        private static readonly Brush HeaderBorderColor = MakeBrush("#E5E7EB");
        private static readonly Brush RowNumBg = Brushes.Transparent;
        private static readonly Brush RowNumFg = MakeBrush("#64748B");
        private static readonly Brush EvenRowBg = MakeBrush("#FAFAFA");
        private static readonly Brush HoverRowBg = MakeBrush("#EFF6FF");
        private static readonly Brush NestedGuideColor = MakeBrush("#DBEAFE");
        private static readonly Brush LinkColor = MakeBrush("#2563EB");
        private static readonly Brush KeyColor = MakeBrush("#475569");
        private static readonly Brush ChipBg = MakeBrush("#ECFDF5");
        private static readonly Brush ChipFg = MakeBrush("#047857");
        private static readonly FontFamily MonoFont = new("Consolas, Cascadia Mono, Courier New");
        private const double IndexColumnWidth = 36;
        private const double TableCornerRadius = 8;
        private const int MaxChipItems = 24;
        private static readonly Brush HighlightBg = MakeBrush("#FBBF24");
        private static readonly Brush HighlightFg = MakeBrush("#1E293B");
        private static readonly Brush CurrentHighlightBg = MakeBrush("#F97316");
        private static readonly Brush NodeHighlightBg = MakeBrush("#DBEAFE");
        private static readonly Brush NormalJsonFg = MakeBrush("#A5F3FC");
        private static readonly Brush GridSearchHighlightBg = MakeBrush("#DBEAFE");
        private static readonly Brush GridSearchCurrentBg = MakeBrush("#2563B8");
        private static readonly Brush GridSearchCurrentFg = Brushes.White;
        private static readonly Brush ClickHighlightBg = MakeBrush("#34D399");
        private static readonly Brush SummaryBg = MakeBrush("#F9FAFB");
        private static readonly Brush SummaryAccentBg = MakeBrush("#F3F4F6");
        private static readonly Brush SummaryTextColor = MakeBrush("#6B7280");
        private static readonly Brush EditorBorderBrush = MakeBrush("#E5E7EB");

        // 左侧搜索
        private List<int> _searchMatches = new();
        private int _currentMatchIndex = -1;
        private int _lastHighlightedMatchIndex = -1;
        private bool _editorSearchResultsTruncated = false;
        private int _currentSearchKeywordLength = 0;
        private bool _isUpdatingText = false;
        private bool _isGridFullscreen = false;
        private bool _isGridEditMode = false;
        private GridLength _leftPanelWidthBeforeFullscreen = new(2, GridUnitType.Star);
        private GridLength _rightPanelWidthBeforeFullscreen = new(3, GridUnitType.Star);
        private double _leftPanelMinWidthBeforeFullscreen = 250;
        private double _rightPanelMinWidthBeforeFullscreen = 350;
        private Thickness _rootLayoutMarginBeforeFullscreen = new(16, 14, 16, 14);
        private Visibility _pageHeaderVisibilityBeforeFullscreen = Visibility.Visible;
        private int _gridPanelColumnBeforeFullscreen = 2;
        private int _gridPanelColumnSpanBeforeFullscreen = 1;
        private CornerRadius _gridPanelCornerRadiusBeforeFullscreen = new(8);
        private Thickness _gridScrollViewerPaddingBeforeFullscreen = new(10, 6, 10, 6);

        private static readonly JsonSerializerOptions EditorJsonOptions = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        // GRID 节点追踪
        private ObservableCollection<JsonGridNode>? _currentNodes;
        private readonly Dictionary<string, (GridToggleHeader header, FrameworkElement content, JsonGridNode node, bool isTable)> _gridSections = new();
        private readonly Dictionary<string, (GridToggleHeader header, StackPanel content, Action render)> _nestedGridSections = new();

        // 右侧 GRID 搜索
        private List<TextBlock> _gridSearchMatches = new();
        private int _gridSearchCurrentIndex = -1;
        private bool _gridSearchResultsTruncated = false;
        private int _gridSearchCollapsedMatchCount = 0;
        private readonly List<(TextBlock tb, Brush originalBg, Brush originalFg)> _gridSearchHighlighted = new();
        private readonly List<(TextBlock tb, Brush originalBg)> _linkedGridHighlighted = new();

        private (int start, int length)? _gridEditorSelection;
        private sealed record GridSearchTarget(string Path, bool IsKey, string Text);
        private JsonElement _gridRoot;

        // 所有 GRID 值 TextBlock
        private readonly List<TextBlock> _allGridValueTextBlocks = new();

        // 搜索结果限制（防止大 JSON 卡死）
        private const int MaxGridSearchMatches = 500;
        private const int MaxJsonHighlights = 200;
        private const int MaxGridAutoExpand = 50;
        private const int MaxAutoGridSyncCharacters = 500_000;
        private const int MaxLinkedJsonHighlightCharacters = 800_000;
        private const int MaxGridEditCharacters = MaxAutoGridSyncCharacters;
        private const int MaxRenderedTableRows = 1_000;
        private const int MaxEditableTableRows = 300;
        private const int MaxRenderedTableColumns = 80;
        private const int MaxRenderedTableCells = 12_000;
        // 每批展开的最大节点数
        private const int ExpandBatchSize = 8;
        // GRID 搜索取消令牌（用于中断上一次搜索）
        private CancellationTokenSource? _gridSearchCts;
        private CancellationTokenSource? _editorSearchCts;
        private int _lastEditorTextLength = 0;
        private bool _replacingDocument;

        private sealed class JsonPathSegment
        {
            public string? PropertyName { get; init; }
            public int? ArrayIndex { get; init; }
        }

        private sealed class GridDataSearchResult
        {
            public required List<string> JsonPaths { get; init; }
            public required bool IsTruncated { get; init; }
        }

        public JsonToolPage()
        {
            InitializeComponent();
            DataObject.AddPastingHandler(TxtJsonEditor, TxtJsonEditor_Pasting);
            _debounceTimer.Interval = TimeSpan.FromMilliseconds(600);
            _debounceTimer.Tick += (s, e) => { _debounceTimer.Stop(); RefreshGridPreservingState(); };
            _searchDebounceTimer.Interval = TimeSpan.FromMilliseconds(250);
            _searchDebounceTimer.Tick += async (s, e) =>
            {
                _searchDebounceTimer.Stop();
                await PerformSearchAsync();
            };

            _gridSearchDebounceTimer.Interval = _searchDebounceTimer.Interval;
            _gridSearchDebounceTimer.Tick += (s, e) => { _gridSearchDebounceTimer.Stop(); PerformGridSearchAsync(); };
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            if (JsonEditorPanel.IsVisible && !IsKeyboardFocusWithin)
                TxtJsonEditor.Focus();
            UpdateEditorActions();
        }

        private void BtnToggleGridFullscreen_Click(object sender, RoutedEventArgs e)
        {
            _isGridFullscreen = !_isGridFullscreen;

            if (_isGridFullscreen)
            {
                _leftPanelWidthBeforeFullscreen = LeftPanelColumn.Width;
                _rightPanelWidthBeforeFullscreen = RightPanelColumn.Width;
                _leftPanelMinWidthBeforeFullscreen = LeftPanelColumn.MinWidth;
                _rightPanelMinWidthBeforeFullscreen = RightPanelColumn.MinWidth;
                _rootLayoutMarginBeforeFullscreen = RootLayout.Margin;
                _pageHeaderVisibilityBeforeFullscreen = PageHeader.Visibility;
                _gridPanelColumnBeforeFullscreen = Grid.GetColumn(GridPanel);
                _gridPanelColumnSpanBeforeFullscreen = Grid.GetColumnSpan(GridPanel);
                _gridPanelCornerRadiusBeforeFullscreen = GridPanel.CornerRadius;
                _gridScrollViewerPaddingBeforeFullscreen = GridScrollViewer.Padding;

                JsonEditorPanel.Visibility = Visibility.Collapsed;
                JsonToolSplitter.Visibility = Visibility.Collapsed;
                PageHeader.Visibility = Visibility.Collapsed;
                RootLayout.Margin = new Thickness(0);
                LeftPanelColumn.MinWidth = 0;
                RightPanelColumn.MinWidth = 0;
                LeftPanelColumn.Width = new GridLength(0);
                SplitterColumn.Width = new GridLength(0);
                RightPanelColumn.Width = new GridLength(1, GridUnitType.Star);
                Grid.SetColumn(GridPanel, 0);
                Grid.SetColumnSpan(GridPanel, 3);
                GridPanel.CornerRadius = new CornerRadius(0);
                GridScrollViewer.Padding = new Thickness(6, 4, 6, 4);
                BtnToggleGridFullscreen.Content = "\u9000\u51fa\u5168\u5c4f";
                SetStatus("数据视图 \u5df2\u8fdb\u5165\u5168\u5c4f\u89c6\u56fe");
            }
            else
            {
                JsonEditorPanel.Visibility = Visibility.Visible;
                JsonToolSplitter.Visibility = Visibility.Visible;
                PageHeader.Visibility = _pageHeaderVisibilityBeforeFullscreen;
                RootLayout.Margin = _rootLayoutMarginBeforeFullscreen;
                LeftPanelColumn.MinWidth = _leftPanelMinWidthBeforeFullscreen;
                RightPanelColumn.MinWidth = _rightPanelMinWidthBeforeFullscreen;
                LeftPanelColumn.Width = _leftPanelWidthBeforeFullscreen;
                SplitterColumn.Width = new GridLength(8);
                RightPanelColumn.Width = _rightPanelWidthBeforeFullscreen;
                Grid.SetColumn(GridPanel, _gridPanelColumnBeforeFullscreen);
                Grid.SetColumnSpan(GridPanel, _gridPanelColumnSpanBeforeFullscreen);
                GridPanel.CornerRadius = _gridPanelCornerRadiusBeforeFullscreen;
                GridScrollViewer.Padding = _gridScrollViewerPaddingBeforeFullscreen;
                BtnToggleGridFullscreen.Content = "\u5168\u5c4f";
                SetStatus("\u5df2\u9000\u51fa 数据视图 \u5168\u5c4f\u89c6\u56fe");
            }
        }

        private void BtnToggleGridEdit_Click(object sender, RoutedEventArgs e)
        {
            if (_isGridEditMode)
                ExitGridEditMode();
            else
                EnterGridEditMode();
        }

        private void EnterGridEditMode()
        {
            if (_lastEditorTextLength > MaxGridEditCharacters)
            {
                MessageBox.Show(
                    $"当前 JSON 较大（约 {_lastEditorTextLength:N0} 字符），右侧表格编辑需要反复解析全文，容易造成长时间卡顿。\n请先在左侧 JSON 编辑，或拆分文件后再使用右侧编辑。",
                    "JSON 过大",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            _isGridEditMode = true;
            BtnToggleGridEdit.Content = "\u7ed3\u675f\u7f16\u8f91";
            RefreshGridPreservingState();
            SetStatus("\u8868\u683c\u7f16\u8f91\u6a21\u5f0f\u5df2\u5f00\u542f");
        }

        private void ExitGridEditMode()
        {
            if (!_isGridEditMode)
                return;

            _isGridEditMode = false;
            BtnToggleGridEdit.Content = "\u5f00\u542f\u7f16\u8f91";
            RefreshGridPreservingState();
            Focus();
            SetStatus("\u8868\u683c\u7f16\u8f91\u6a21\u5f0f\u5df2\u5173\u95ed");
        }

        private void RefreshGridPreservingState()
        {
            var expandedSectionKeys = CollectExpandedSectionKeys();
            RebuildGrid();
            RestoreExpandedSections(expandedSectionKeys);
        }

        private HashSet<string> CollectExpandedSectionKeys()
        {
            var expanded = new HashSet<string>(StringComparer.Ordinal);
            foreach (var section in _gridSections.Values)
            {
                if (section.content.Visibility == Visibility.Visible)
                {
                    expanded.Add(GetSectionStateKey(section.isTable, section.node));
                }
            }

            foreach (var section in _nestedGridSections)
            {
                if (section.Value.content.Visibility == Visibility.Visible)
                {
                    expanded.Add(GetNestedSectionStateKey(section.Key));
                }
            }
            return expanded;
        }

        private void RestoreExpandedSections(HashSet<string> expandedSectionKeys)
        {
            if (expandedSectionKeys.Count == 0)
            {
                return;
            }

            bool expandedInPass;
            do
            {
                expandedInPass = false;
                foreach (var section in _gridSections.Values.ToList())
                {
                    if (section.content.Visibility == Visibility.Visible)
                    {
                        continue;
                    }

                    if (!expandedSectionKeys.Contains(GetSectionStateKey(section.isTable, section.node)))
                    {
                        continue;
                    }

                    ExpandGridSection(section.header, section.content, section.node);
                    expandedInPass = true;
                }

                foreach (var section in _nestedGridSections.ToList())
                {
                    if (section.Value.content.Visibility == Visibility.Visible)
                    {
                        continue;
                    }

                    if (!expandedSectionKeys.Contains(GetNestedSectionStateKey(section.Key)))
                    {
                        continue;
                    }

                    ExpandNestedGridSection(section.Value.header, section.Value.content, section.Value.render);
                    expandedInPass = true;
                }
            }
            while (expandedInPass);
        }

        private static string GetSectionStateKey(bool isTable, JsonGridNode node)
            => $"{(isTable ? "tbl" : "obj")}::{node.JsonPath}";

        private static string GetNestedSectionStateKey(string jsonPath)
            => $"nested::{jsonPath}";

        // ==================== JSON 文本辅助 ====================

        private string GetEditorText()
        {
            return TxtJsonEditor.Text.TrimEnd('\r', '\n');
        }

        private void SetEditorText(string text)
        {
            CancelEditorSearch();
            ClearSearchHighlights();
            _isUpdatingText = true;
            try
            {
                TxtJsonEditor.Text = NormalizeEditorNewLines(text);
                TxtJsonEditor.CaretIndex = 0;
                TxtJsonEditor.ScrollToHome();
                _lastEditorTextLength = TxtJsonEditor.Text.Length;
            }
            finally
            {
                _isUpdatingText = false;
            }

            UpdateEditorActions();
        }

        private static string NormalizeEditorNewLines(string text)
            => text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", Environment.NewLine);

        private void TxtJsonEditor_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isUpdatingText) return;
            TrackEditorTextLength(e);
            UpdateEditorActions();
            _debounceTimer.Stop();
            if (_replacingDocument) return;

            // 编辑期间取消旧定位，防止异步结果把光标拉回去。
            if (SearchPanel.IsVisible) ToggleSearchPanel(false);
            if (GridSearchPanel.IsVisible) ToggleGridSearchPanel(false);
            if (_lastEditorTextLength == 0)
            {
                _isGridEditMode = false;
                BtnToggleGridEdit.Content = "开启编辑";
                ClearGridState();
                SetStatus("就绪");
                return;
            }

            if (_lastEditorTextLength > MaxAutoGridSyncCharacters)
            {
                ClearGridState();
                SetStatus($"JSON 较大（约 {_lastEditorTextLength:N0} 字符），已暂停自动同步 数据视图");
                return;
            }

            GridContainer.IsEnabled = false;
            SetStatus("等待同步…");
            _debounceTimer.Start();
        }

        private void UpdateEditorActions()
        {
            bool enabled = _lastEditorTextLength > 0;
            BtnBeautify.IsEnabled = BtnMinify.IsEnabled = BtnValidate.IsEnabled = enabled;
            BtnExportJson.IsEnabled = BtnExportCsv.IsEnabled = BtnToggleGridEdit.IsEnabled = enabled;
            BtnClear.IsEnabled = BtnCopyCompact.IsEnabled = enabled;
        }

        private void TxtJsonEditor_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (e.IsDragDrop || TxtJsonEditor.SelectionLength != TxtJsonEditor.Text.Length) return;

            _replacingDocument = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _replacingDocument = false;
                LoadDocument(GetEditorText(), fromPaste: true);
            }), DispatcherPriority.DataBind);
        }

        private void LoadDocument(string content, bool fromPaste)
        {
            string formatted;
            try
            {
                formatted = fromPaste && (string.IsNullOrWhiteSpace(content) || content.Length > MaxAutoGridSyncCharacters)
                    ? content : BeautifyJsonForEditor(RemoveUtf8Bom(content));
            }
            catch (JsonException) when (fromPaste)
            {
                // 保留无效粘贴的原文，方便就地修正。
                formatted = content;
            }

            _debounceTimer.Stop();
            ToggleSearchPanel(false);
            ToggleGridSearchPanel(false);
            _isGridEditMode = false;
            BtnToggleGridEdit.Content = "开启编辑";
            if (fromPaste)
            {
                // 通过选区替换保留原生撤销记录。
                if (formatted != content)
                {
                    TxtJsonEditor.Select(0, 0);
                    ApplyAutoFormattedEditorText(content, formatted);
                }
            }
            else
                SetEditorText(formatted);

            ClearGridState();
            RebuildGrid();
            if (_currentNodes?.FirstOrDefault() is { HasTable: true } root &&
                _gridSections.TryGetValue(GetSectionStateKey(true, root), out var section))
                ExpandGridSection(section.header, section.content, root);

            TxtJsonEditor.Focus();
            TxtJsonEditor.Select(0, 0);
            TxtJsonEditor.ScrollToHome();
            GridScrollViewer.ScrollToHome();
        }

        private void TrackEditorTextLength(TextChangedEventArgs e)
        {
            foreach (var change in e.Changes)
            {
                _lastEditorTextLength += change.AddedLength - change.RemovedLength;
            }

            if (_lastEditorTextLength < 0)
            {
                _lastEditorTextLength = 0;
            }
        }

        // ==================== Ctrl+F 智能判断 ====================

        private void FindCommand_Executed(object sender, ExecutedRoutedEventArgs e)
        {
            if (_isGridFullscreen || IsGridFocused())
                ToggleGridSearchPanel(true);
            else
            {
                string selection = TxtJsonEditor.IsKeyboardFocusWithin ? TxtJsonEditor.SelectedText : "";
                ToggleSearchPanel(true);
                if (selection.Length > 0 && !selection.Contains('\n'))
                {
                    TxtSearchKeyword.Text = selection;
                    TxtSearchKeyword.SelectAll();
                    _ = PerformSearchAsync();
                }
            }
        }

        private void EscCommand_Executed(object sender, ExecutedRoutedEventArgs e)
        {
            if (GridSearchPanel.Visibility == Visibility.Visible)
                ToggleGridSearchPanel(false);
            else if (SearchPanel.Visibility == Visibility.Visible)
                ToggleSearchPanel(false);
            else if (_isGridEditMode)
                ExitGridEditMode();
        }

        private bool IsGridFocused()
        {
            var focused = Keyboard.FocusedElement as DependencyObject;
            while (focused != null)
            {
                if (focused == GridContainer || focused == GridScrollViewer || focused == TxtGridSearchKeyword)
                    return true;
                focused = VisualTreeHelper.GetParent(focused);
            }
            return false;
        }

        // ==================== 左侧 JSON 搜索 ====================

        private void BtnToggleSearch_Click(object sender, RoutedEventArgs e)
            => ToggleSearchPanel(SearchPanel.Visibility != Visibility.Visible);

        private void BtnCloseSearch_Click(object sender, RoutedEventArgs e)
            => ToggleSearchPanel(false);

        private void ToggleSearchPanel(bool show)
        {
            bool restoreFocus = !show && SearchPanel.IsKeyboardFocusWithin;
            SearchPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                if (GridSearchPanel.IsVisible) ToggleGridSearchPanel(false);
                TxtSearchKeyword.Focus();
                TxtSearchKeyword.SelectAll();
            }
            else
            {
                CancelEditorSearch();
                ClearSearchHighlights();
                TxtSearchKeyword.Text = "";
                TxtSearchCount.Text = "";
                ClearGridHighlights();
                if (restoreFocus) TxtJsonEditor.Focus();
            }
        }

        private void TxtSearchKeyword_TextChanged(object sender, TextChangedEventArgs e)
            => QueueEditorSearch();

        private void SearchOptionChanged(object sender, RoutedEventArgs e)
            => QueueEditorSearch();

        private async void TxtSearchKeyword_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                _searchDebounceTimer.Stop();
                if (_searchMatches.Count == 0 && !string.IsNullOrEmpty(TxtSearchKeyword.Text))
                    await PerformSearchAsync();
                else
                    NavigateMatch(Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1);
            }
            else if (e.Key == Key.Escape)
            {
                ToggleSearchPanel(false);
                e.Handled = true;
            }
        }

        private void BtnSearchPrev_Click(object sender, RoutedEventArgs e) => NavigateMatch(-1);
        private void BtnSearchNext_Click(object sender, RoutedEventArgs e) => NavigateMatch(1);

        private void QueueEditorSearch()
        {
            string keyword = TxtSearchKeyword.Text ?? "";
            CancelEditorSearch();
            TxtSearchCount.Foreground = MakeBrush("#334155");
            TxtSearchCount.Text = "";
            ClearSearchHighlights();
            ClearGridHighlights();
            if (keyword.Length > 0) _searchDebounceTimer.Start();
        }

        private void CancelEditorSearch()
        {
            _searchDebounceTimer.Stop();
            _editorSearchCts?.Cancel();
            _editorSearchCts?.Dispose();
            _editorSearchCts = null;
        }

        private async Task PerformSearchAsync()
        {
            CancelEditorSearch();
            var cts = new CancellationTokenSource();
            _editorSearchCts = cts;
            var token = cts.Token;

            try
            {
                ClearSearchHighlights();
                ClearGridHighlights();
                _searchMatches.Clear();
                _currentMatchIndex = -1;
                _lastHighlightedMatchIndex = -1;
                _editorSearchResultsTruncated = false;

                string keyword = TxtSearchKeyword.Text ?? "";
                if (string.IsNullOrEmpty(keyword)) { TxtSearchCount.Text = ""; return; }
                StringComparison comparison = GetLeftSearchComparison();

                TxtSearchCount.Text = "搜索中...";
                string editorText = GetEditorText();
                var offsets = await Task.Run(
                    () => FindEditorMatchOffsets(editorText, keyword, comparison, MaxJsonHighlights + 1, token),
                    token);

                if (!IsCurrentEditorSearch(cts, token)) return;

                int highlightCount = Math.Min(offsets.Count, MaxJsonHighlights);
                _editorSearchResultsTruncated = offsets.Count > MaxJsonHighlights;
                _currentSearchKeywordLength = keyword.Length;
                _searchMatches.AddRange(offsets.Take(highlightCount));

                if (!IsCurrentEditorSearch(cts, token)) return;

                if (_searchMatches.Count > 0)
                {
                    _currentMatchIndex = 0;
                    HighlightCurrentMatch();
                    TxtSearchCount.Text = FormatEditorSearchCount();
                    HighlightGridMatches(keyword, comparison);
                }
                else
                {
                    TxtSearchCount.Foreground = Brushes.Firebrick;
                    TxtSearchCount.Text = "无匹配";
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                if (ReferenceEquals(_editorSearchCts, cts))
                {
                    _editorSearchCts = null;
                    cts.Dispose();
                }
            }
        }

        private void PerformSearch()
        {
            ClearSearchHighlights();
            ClearGridHighlights();
            _searchMatches.Clear();
            _currentMatchIndex = -1;

            string keyword = TxtSearchKeyword.Text ?? "";
            if (string.IsNullOrEmpty(keyword)) { TxtSearchCount.Text = ""; return; }
            StringComparison comparison = GetLeftSearchComparison();

            _currentSearchKeywordLength = keyword.Length;
            _searchMatches.AddRange(FindEditorMatches(keyword, comparison, MaxJsonHighlights));

            if (_searchMatches.Count > 0)
            {
                _currentMatchIndex = 0;
                HighlightCurrentMatch();
                string suffix = _searchMatches.Count >= MaxJsonHighlights ? "+" : "";
                TxtSearchCount.Text = $"1/{_searchMatches.Count}{suffix}";
                HighlightGridMatches(keyword, comparison);
            }
            else
            {
                TxtSearchCount.Text = "无匹配";
            }
        }

        private StringComparison GetLeftSearchComparison()
            => ChkSearchCaseSensitive?.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        private bool IsCurrentEditorSearch(CancellationTokenSource cts, CancellationToken token)
            => ReferenceEquals(_editorSearchCts, cts) && !token.IsCancellationRequested;

        private string FormatEditorSearchCount()
        {
            string suffix = _editorSearchResultsTruncated ? "+" : "";
            return $"{_currentMatchIndex + 1}/{_searchMatches.Count}{suffix}";
        }

        private static List<int> FindEditorMatchOffsets(
            string text,
            string keyword,
            StringComparison comparison,
            int maxMatches,
            CancellationToken token)
        {
            var matches = new List<int>();
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(keyword) || maxMatches <= 0)
            {
                return matches;
            }

            int startIndex = 0;
            while (matches.Count < maxMatches)
            {
                token.ThrowIfCancellationRequested();

                int matchIndex = text.IndexOf(keyword, startIndex, comparison);
                if (matchIndex < 0)
                {
                    break;
                }

                matches.Add(matchIndex);
                startIndex = matchIndex + Math.Max(keyword.Length, 1);
            }

            return matches;
        }

        private List<int> FindEditorMatches(string keyword, StringComparison comparison, int maxMatches)
        {
            var matches = new List<int>();
            if (string.IsNullOrEmpty(keyword) || maxMatches <= 0)
            {
                return matches;
            }

            string text = GetEditorText();
            if (string.IsNullOrEmpty(text))
            {
                return matches;
            }

            int startIndex = 0;
            while (matches.Count < maxMatches)
            {
                int matchIndex = text.IndexOf(keyword, startIndex, comparison);
                if (matchIndex < 0)
                {
                    break;
                }

                matches.Add(matchIndex);
                startIndex = matchIndex + Math.Max(keyword.Length, 1);
            }

            return matches;
        }

        private void HighlightCurrentMatch(bool focusEditor = false, bool scrollToMatch = true)
        {
            if (_currentMatchIndex < 0 || _currentMatchIndex >= _searchMatches.Count) return;
            int start = _searchMatches[_currentMatchIndex];
            int length = Math.Max(_currentSearchKeywordLength, 0);
            SelectEditorRange(start, length, focusEditor, scrollToMatch);
            JsonSyntax.SetSearchHighlight(start, length);
            _lastHighlightedMatchIndex = _currentMatchIndex;
        }

        private void NavigateMatch(int direction)
        {
            if (_searchMatches.Count == 0) return;
            _currentMatchIndex += direction;
            if (_currentMatchIndex >= _searchMatches.Count)
            {
                _currentMatchIndex = 0;
                ToastService.Show(this, "已回到第一条");
            }
            if (_currentMatchIndex < 0) _currentMatchIndex = _searchMatches.Count - 1;
            HighlightCurrentMatch();
            TxtSearchCount.Text = FormatEditorSearchCount();
        }

        private void ClearSearchHighlights()
        {
            JsonSyntax?.SetSearchHighlight(-1, 0);
            ClearSelectionForMatches(_searchMatches, _currentMatchIndex, _currentSearchKeywordLength);

            if (_searchMatches.Count == 0)
            {
                _currentMatchIndex = -1;
                _lastHighlightedMatchIndex = -1;
                _editorSearchResultsTruncated = false;
                _currentSearchKeywordLength = 0;
                return;
            }
            _searchMatches.Clear();
            _currentMatchIndex = -1;
            _lastHighlightedMatchIndex = -1;
            _editorSearchResultsTruncated = false;
            _currentSearchKeywordLength = 0;
        }

        private void ClearSelectionForMatches(IReadOnlyList<int> matches, int currentIndex, int keywordLength)
        {
            if (keywordLength <= 0 || TxtJsonEditor.SelectionLength <= 0)
                return;

            int selectionStart = TxtJsonEditor.SelectionStart;
            bool isTrackedSelection = currentIndex >= 0 &&
                currentIndex < matches.Count &&
                matches[currentIndex] == selectionStart &&
                TxtJsonEditor.SelectionLength == keywordLength;

            if (!isTrackedSelection && matches.Count > 0)
                isTrackedSelection = matches.Contains(selectionStart) && TxtJsonEditor.SelectionLength == keywordLength;

            if (isTrackedSelection)
                TxtJsonEditor.Select(selectionStart, 0);
        }

        private void SelectEditorRange(int start, int length, bool focusEditor = true, bool scrollToMatch = true)
        {
            if (start < 0 || start > TxtJsonEditor.Text.Length)
                return;

            length = Math.Min(length, TxtJsonEditor.Text.Length - start);
            if (focusEditor) TxtJsonEditor.Focus();
            TxtJsonEditor.Select(start, length);
            if (scrollToMatch)
            {
                var rect = TxtJsonEditor.GetRectFromCharacterIndex(start);
                if (!rect.IsEmpty)
                    TxtJsonEditor.ScrollToVerticalOffset(Math.Max(0,
                        TxtJsonEditor.VerticalOffset + rect.Top - TxtJsonEditor.ViewportHeight / 3));
            }
        }

        // ==================== 左侧搜索 → 右侧 GRID 联动（只高亮已渲染的，不强制展开） ====================

        private void HighlightGridMatches(string keyword, StringComparison comparison)
        {
            if (_currentNodes == null) return;
            HighlightRenderedGridMatches(keyword, comparison);
        }

        private void HighlightRenderedGridMatches(string keyword, StringComparison comparison)
        {
            int highlightedCount = 0;
            foreach (var tb in EnumerateSearchableGridTextBlocks(GridContainer))
            {
                if (highlightedCount >= MaxGridSearchMatches) break;
                if (tb.Tag is not GridSearchTarget || string.IsNullOrEmpty(tb.Text)) continue;
                if (!IsTextBlockVisible(tb)) continue;
                if (!ContainsKeyword(GetSearchableText(tb), keyword, comparison)) continue;

                _linkedGridHighlighted.Add((tb, tb.Background));
                tb.Background = NodeHighlightBg;
                highlightedCount++;
            }
        }

        private bool NodeContainsKeyword(JsonGridNode node, string keyword, StringComparison comparison = StringComparison.OrdinalIgnoreCase)
        {
            if (ContainsKeyword(node.Key, keyword, comparison) ||
                ContainsKeyword(node.Value, keyword, comparison))
                return true;
            foreach (var child in node.Children)
                if (NodeContainsKeyword(child, keyword, comparison)) return true;
            foreach (var row in node.TableRows)
                foreach (var cell in row.Cells)
                    if (CellContainsKeyword(cell, keyword, comparison))
                        return true;
            return false;
        }

        private bool CellContainsKeyword(JsonGridCell cell, string keyword, StringComparison comparison = StringComparison.OrdinalIgnoreCase)
        {
            if (ContainsKeyword(cell.ColumnName, keyword, comparison) ||
                ContainsKeyword(cell.Value, keyword, comparison) ||
                ContainsKeyword(cell.NestedSummary, keyword, comparison))
            {
                return true;
            }

            foreach (var nested in cell.NestedChildren)
            {
                if (NodeContainsKeyword(nested, keyword, comparison))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsKeyword(string? text, string keyword, StringComparison comparison)
            => !string.IsNullOrEmpty(text) && text.Contains(keyword, comparison);

        /// <summary>表头显示大写时，搜索仍按 Tag 中的原始键名匹配。</summary>
        private static string GetSearchableText(TextBlock textBlock)
            => textBlock.Tag is GridSearchTarget target ? target.Text : textBlock.Text;

        private void ExpandMatchingGridSections(string keyword, StringComparison comparison, int maxTotalExpand)
        {
            int totalExpanded = 0;
            bool expandedInPass;

            do
            {
                expandedInPass = false;
                foreach (var kvp in _gridSections.ToList())
                {
                    if (totalExpanded >= maxTotalExpand)
                    {
                        return;
                    }

                    var (header, content, node, _) = kvp.Value;
                    if (content.Visibility != Visibility.Collapsed || !NodeContainsKeyword(node, keyword, comparison))
                    {
                        continue;
                    }

                    ExpandGridSection(header, content, node);
                    totalExpanded++;
                    expandedInPass = true;
                }
            }
            while (expandedInPass && totalExpanded < maxTotalExpand);
        }

        private void ExpandGridSection(GridToggleHeader header, FrameworkElement content, JsonGridNode node)
        {
            content.Visibility = Visibility.Visible;
            header.SetExpanded(true);

            if (content is StackPanel stackPanel && stackPanel.Children.Count == 0)
            {
                if (node.HasTable)
                {
                    RenderTableContent(node, stackPanel, 0, false);
                }
                else if (node.IsContainer)
                {
                    foreach (var child in node.Children)
                    {
                        RenderNode(child, stackPanel, 1);
                    }
                }
            }
        }

        private static void ExpandNestedGridSection(GridToggleHeader header, StackPanel content, Action render)
        {
            content.Visibility = Visibility.Visible;
            header.SetExpanded(true);

            if (content.Children.Count == 0)
            {
                render();
            }
        }

        private void HighlightGridCells(Panel container, string keyword, StringComparison comparison)
        {
            foreach (var child in container.Children)
            {
                if (child is Border border) HighlightInElement(border, keyword, comparison);
                else if (child is Grid grid)
                    foreach (var gc in grid.Children)
                        if (gc is Border b) HighlightInElement(b, keyword, comparison);
                else if (child is StackPanel sp) HighlightGridCells(sp, keyword, comparison);
            }
        }

        private void HighlightInElement(Border border, string keyword, StringComparison comparison)
        {
            if (border.Child is TextBlock tb)
            {
                if (ContainsKeyword(tb.Text, keyword, comparison))
                    tb.Background = NodeHighlightBg;
            }
            else if (border.Child is StackPanel sp)
            {
                foreach (var c in sp.Children)
                    if (c is TextBlock stb && ContainsKeyword(stb.Text, keyword, comparison))
                        stb.Background = NodeHighlightBg;
            }
            else if (border.Child is Grid g)
            {
                foreach (var gc in g.Children)
                    if (gc is Border gb) HighlightInElement(gb, keyword, comparison);
            }
        }

        private void ClearGridHighlights()
        {
            foreach (var (tb, originalBg) in _linkedGridHighlighted)
            {
                tb.Background = originalBg;
            }
            _linkedGridHighlighted.Clear();
        }

        private void ClearCellHighlights(Panel container)
        {
            foreach (var child in container.Children)
            {
                if (child is Border border) ClearBorderHighlight(border);
                else if (child is Grid grid)
                    foreach (var gc in grid.Children)
                        if (gc is Border b) ClearBorderHighlight(b);
                else if (child is StackPanel sp) ClearCellHighlights(sp);
            }
        }

        private void ClearBorderHighlight(Border border)
        {
            if (border.Child is TextBlock tb && tb.Background == NodeHighlightBg)
                tb.Background = Brushes.Transparent;
            else if (border.Child is StackPanel sp)
                foreach (var c in sp.Children)
                    if (c is TextBlock stb && stb.Background == NodeHighlightBg)
                        stb.Background = Brushes.Transparent;
        }

        // ==================== 右侧 GRID 搜索（防抖 + 分批展开 + 限量） ====================

        private void BtnToggleGridSearch_Click(object sender, RoutedEventArgs e)
            => ToggleGridSearchPanel(GridSearchPanel.Visibility != Visibility.Visible);

        private void BtnCloseGridSearch_Click(object sender, RoutedEventArgs e)
            => ToggleGridSearchPanel(false);

        private void ToggleGridSearchPanel(bool show)
        {
            bool restoreFocus = !show && GridSearchPanel.IsKeyboardFocusWithin;
            GridSearchPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                if (SearchPanel.IsVisible) ToggleSearchPanel(false);
                TxtGridSearchKeyword.Focus();
                TxtGridSearchKeyword.SelectAll();
            }
            else
            {
                CancelGridSearch();
                ClearGridSearchHighlights();
                ClearClickHighlights();
                TxtGridSearchKeyword.Text = "";
                TxtGridSearchCount.Text = "";
                if (restoreFocus) GridScrollViewer.Focus();
            }
        }

        private void TxtGridSearchKeyword_TextChanged(object sender, TextChangedEventArgs e)
            => QueueGridSearch();

        private void GridSearchOptionChanged(object sender, RoutedEventArgs e)
            => QueueGridSearch();

        private void QueueGridSearch()
        {
            CancelGridSearch();
            ClearGridSearchHighlights();
            ClearClickHighlights();
            TxtGridSearchCount.Foreground = MakeBrush("#334155");
            TxtGridSearchCount.Text = "";
            if (GridSearchPanel.Visibility == Visibility.Visible && TxtGridSearchKeyword.Text.Length > 0)
                _gridSearchDebounceTimer.Start();
        }

        private void TxtGridSearchKeyword_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                _gridSearchDebounceTimer.Stop();
                if (_gridSearchMatches.Count == 0)
                {
                    CancelGridSearch();
                    PerformGridSearchAsync();
                }
                else
                    NavigateGridMatch(Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                ToggleGridSearchPanel(false);
                e.Handled = true;
            }
        }

        private void BtnGridSearchPrev_Click(object sender, RoutedEventArgs e) => NavigateGridMatch(-1);
        private void BtnGridSearchNext_Click(object sender, RoutedEventArgs e) => NavigateGridMatch(1);

        /// <summary>取消正在进行的 GRID 搜索</summary>
        private void CancelGridSearch()
        {
            _gridSearchDebounceTimer.Stop();
            _gridSearchCts?.Cancel();
            _gridSearchCts?.Dispose();
            _gridSearchCts = null;
        }

        /// <summary>GRID 搜索入口（防抖 Timer 调用）</summary>
        private void PerformGridSearchAsync()
        {
            ClearGridSearchHighlights();
            ClearClickHighlights();
            if (!GridContainer.IsEnabled)
            {
                TxtGridSearchCount.Text = "数据尚未同步";
                return;
            }

            string keyword = TxtGridSearchKeyword.Text ?? "";
            if (string.IsNullOrEmpty(keyword)) { TxtGridSearchCount.Text = ""; return; }
            StringComparison comparison = GetGridSearchComparison();

            if (_currentNodes == null || _currentNodes.Count == 0)
            {
                TxtGridSearchCount.Text = "数据视图 暂无可查找内容";
                return;
            }

            TxtGridSearchCount.Text = "搜索中...";

            _gridSearchCts = new CancellationTokenSource();
            var token = _gridSearchCts.Token;

            _ = ExpandAndSearchAsync(keyword, comparison, token);
        }

        /// <summary>
        /// 分批展开包含关键字的折叠节点，每批展开后搜索新渲染的 TextBlock。
        /// 使用 Dispatcher 让出 UI 线程，避免卡死。
        /// </summary>
        private StringComparison GetGridSearchComparison()
            => ChkGridSearchCaseSensitive?.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        private async Task ExpandAndSearchAsync(string keyword, StringComparison comparison, CancellationToken token)
        {
            try
            {
                var nodes = _currentNodes?.ToList();
                if (nodes == null || nodes.Count == 0) return;

                var dataMatches = await Task.Run(
                    () => CollectGridDataSearchResults(nodes, keyword, comparison, MaxGridSearchMatches + 1, token),
                    token);

                if (token.IsCancellationRequested) return;

                _gridSearchResultsTruncated = dataMatches.IsTruncated;

                if (dataMatches.JsonPaths.Count == 0)
                {
                    UpdateGridSearchCountText();
                    return;
                }

                var pathsToReveal = dataMatches.JsonPaths
                    .Take(MaxGridAutoExpand)
                    .ToList();

                await RevealGridSearchPathsAsync(pathsToReveal, token);

                if (token.IsCancellationRequested) return;

                CollectGridSearchMatches(keyword, comparison, token);

                if (token.IsCancellationRequested) return;

                _gridSearchCollapsedMatchCount = Math.Max(0, dataMatches.JsonPaths.Count - _gridSearchMatches.Count);
                UpdateGridSearchCountText();
            }
            catch (OperationCanceledException) { }
        }

        private static GridDataSearchResult CollectGridDataSearchResults(
            IReadOnlyList<JsonGridNode> nodes,
            string keyword,
            StringComparison comparison,
            int maxMatches,
            CancellationToken token)
        {
            var paths = new List<string>();
            bool matchLimitReached = false;
            bool previewTruncated = false;

            foreach (var node in nodes)
            {
                ScanNode(node);
                if (matchLimitReached) break;
            }

            return new GridDataSearchResult
            {
                JsonPaths = paths,
                IsTruncated = matchLimitReached || previewTruncated
            };

            void ScanNode(JsonGridNode node)
            {
                token.ThrowIfCancellationRequested();
                if (matchLimitReached) return;
                previewTruncated |= node.IsTablePreviewTruncated;

                AddIfMatch(node.JsonPath, node.Key, node.Value);

                foreach (var child in node.Children)
                {
                    ScanNode(child);
                    if (matchLimitReached) return;
                }

                foreach (var row in node.TableRows)
                {
                    foreach (var cell in row.Cells)
                    {
                        AddIfMatch(cell.JsonPath, cell.ColumnName, cell.Value, cell.NestedSummary);
                        foreach (var nested in cell.NestedChildren)
                        {
                            ScanNode(nested);
                            if (matchLimitReached) return;
                        }

                        if (matchLimitReached) return;
                    }
                }
            }

            void AddIfMatch(string path, params string?[] values)
            {
                token.ThrowIfCancellationRequested();
                if (matchLimitReached) return;

                foreach (var value in values)
                {
                    if (string.IsNullOrEmpty(value)) continue;

                    if (value.Contains(keyword, comparison))
                    {
                        if (!string.IsNullOrEmpty(path) && !paths.Contains(path))
                            paths.Add(path);

                        if (paths.Count >= maxMatches)
                        {
                            matchLimitReached = true;
                        }

                        return;
                    }
                }
            }
        }

        private async Task RevealGridSearchPathsAsync(IReadOnlyList<string> jsonPaths, CancellationToken token)
        {
            int expanded = 0;
            var uniqueSectionKeys = new HashSet<string>(StringComparer.Ordinal);

            foreach (var path in jsonPaths)
            {
                token.ThrowIfCancellationRequested();
                bool expandedInPass;

                do
                {
                    expandedInPass = false;
                    foreach (var section in _gridSections.Values.ToList())
                    {
                        token.ThrowIfCancellationRequested();
                        if (!IsAncestorPath(section.node.JsonPath, path)) continue;
                        if (section.content.Visibility == Visibility.Visible) continue;

                        string sectionKey = GetSectionStateKey(section.isTable, section.node);
                        if (uniqueSectionKeys.Add(sectionKey))
                        {
                            ExpandGridSection(section.header, section.content, section.node);
                            expanded++;
                            expandedInPass = true;
                            if (expanded % ExpandBatchSize == 0)
                                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
                        }

                        if (expanded >= MaxGridAutoExpand)
                            return;
                    }

                    foreach (var section in _nestedGridSections.ToList())
                    {
                        token.ThrowIfCancellationRequested();
                        if (!IsAncestorPath(section.Key, path)) continue;
                        if (section.Value.content.Visibility == Visibility.Visible) continue;

                        string sectionKey = GetNestedSectionStateKey(section.Key);
                        if (uniqueSectionKeys.Add(sectionKey))
                        {
                            ExpandNestedGridSection(
                                section.Value.header,
                                section.Value.content,
                                section.Value.render);
                            expanded++;
                            expandedInPass = true;
                        }

                        if (expanded >= MaxGridAutoExpand)
                            return;
                    }

                    if (expandedInPass)
                        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
                }
                while (expandedInPass);
            }
        }

        private static bool IsAncestorPath(string ancestorPath, string targetPath)
        {
            if (string.IsNullOrEmpty(ancestorPath) || string.IsNullOrEmpty(targetPath))
                return false;

            return targetPath.Equals(ancestorPath, StringComparison.Ordinal) ||
                   targetPath.StartsWith(ancestorPath + "/", StringComparison.Ordinal);
        }

        /// <summary>在所有已渲染且可见的 TextBlock 中收集匹配项并高亮</summary>
        private void CollectGridSearchMatches(string keyword, StringComparison comparison, CancellationToken token)
        {
            int matchCount = 0;
            foreach (var tb in EnumerateSearchableGridTextBlocks(GridContainer))
            {
                if (token.IsCancellationRequested) return;
                if (matchCount >= MaxGridSearchMatches) break;
                if (tb.Tag is not GridSearchTarget || string.IsNullOrEmpty(tb.Text)) continue;
                if (!ContainsKeyword(GetSearchableText(tb), keyword, comparison)) continue;
                if (!IsTextBlockVisible(tb)) continue;

                _gridSearchMatches.Add(tb);
                _gridSearchHighlighted.Add((tb, tb.Background, tb.Foreground));
                tb.Background = GridSearchHighlightBg;
                matchCount++;
            }

            if (_gridSearchMatches.Count > 0)
            {
                _gridSearchCurrentIndex = 0;
                HighlightCurrentGridMatch();
            }
        }

        /// <summary>检查 TextBlock 是否在可见的父容器链中</summary>
        private static IEnumerable<TextBlock> EnumerateSearchableGridTextBlocks(DependencyObject root)
        {
            var pending = new Stack<DependencyObject>();
            pending.Push(root);
            while (pending.TryPop(out var current))
            {
                if (current is TextBlock textBlock)
                    yield return textBlock;

                for (int i = VisualTreeHelper.GetChildrenCount(current) - 1; i >= 0; i--)
                    pending.Push(VisualTreeHelper.GetChild(current, i));
            }
        }

        private static bool IsTextBlockVisible(TextBlock tb)
        {
            DependencyObject? current = tb;
            while (current != null)
            {
                if (current is UIElement ui && ui.Visibility != Visibility.Visible)
                    return false;
                current = VisualTreeHelper.GetParent(current);
            }
            return true;
        }

        private void HighlightCurrentGridMatch()
        {
            if (_gridSearchCurrentIndex < 0 || _gridSearchCurrentIndex >= _gridSearchMatches.Count) return;

            // 恢复所有为浅紫色
            foreach (var tb in _gridSearchMatches)
            {
                tb.Background = GridSearchHighlightBg;
                var entry = _gridSearchHighlighted.FirstOrDefault(x => x.tb == tb);
                if (entry.tb != null) tb.Foreground = entry.originalFg;
            }

            // 当前匹配深紫色白字
            var current = _gridSearchMatches[_gridSearchCurrentIndex];
            current.Background = GridSearchCurrentBg;
            current.Foreground = GridSearchCurrentFg;
            GridContainer.UpdateLayout();
            var position = current.TranslatePoint(new Point(), GridContainer);
            GridScrollViewer.ScrollToVerticalOffset(Math.Max(0, position.Y - GridScrollViewer.ViewportHeight / 3));
            if (position.X < GridScrollViewer.HorizontalOffset ||
                position.X + current.ActualWidth > GridScrollViewer.HorizontalOffset + GridScrollViewer.ViewportWidth)
                GridScrollViewer.ScrollToHorizontalOffset(Math.Max(0, position.X - 12));

            ClearClickHighlights();
            if (current.Tag is GridSearchTarget target)
            {
                if (!_isGridFullscreen && _lastEditorTextLength <= MaxLinkedJsonHighlightCharacters)
                    TrySelectEditorPath(target.Path, target.IsKey, focusEditor: false);
                ShowGridPath(target.Path);
            }
        }

        private void NavigateGridMatch(int direction)
        {
            if (_gridSearchMatches.Count == 0) return;
            _gridSearchCurrentIndex += direction;
            if (_gridSearchCurrentIndex >= _gridSearchMatches.Count)
            {
                _gridSearchCurrentIndex = 0;
                ToastService.Show(this, "已回到第一条");
            }
            if (_gridSearchCurrentIndex < 0) _gridSearchCurrentIndex = _gridSearchMatches.Count - 1;
            HighlightCurrentGridMatch();
            UpdateGridSearchCountText();
        }

        private void UpdateGridSearchCountText()
        {
            string suffix = _gridSearchResultsTruncated ? "+" : "";

            if (_gridSearchMatches.Count > 0)
            {
                string extra = _gridSearchCollapsedMatchCount > 0
                    ? $"（另有 {_gridSearchCollapsedMatchCount:N0}{suffix} 个未渲染匹配）"
                    : suffix;
                TxtGridSearchCount.Text = $"{_gridSearchCurrentIndex + 1}/{_gridSearchMatches.Count}{extra}";
                return;
            }

            if (_gridSearchCollapsedMatchCount > 0)
            {
                TxtGridSearchCount.Text = $"找到 {_gridSearchCollapsedMatchCount:N0}{suffix} 个匹配，当前未渲染显示";
                return;
            }

            TxtGridSearchCount.Foreground = Brushes.Firebrick;
            TxtGridSearchCount.Text = _gridSearchResultsTruncated ? "无匹配（已限量扫描）" : "无匹配";
        }

        private void ClearGridSearchHighlights()
        {
            foreach (var (tb, originalBg, originalFg) in _gridSearchHighlighted)
            {
                tb.Background = originalBg;
                tb.Foreground = originalFg;
            }
            _gridSearchHighlighted.Clear();
            _gridSearchMatches.Clear();
            _gridSearchCurrentIndex = -1;
            _gridSearchResultsTruncated = false;
            _gridSearchCollapsedMatchCount = 0;

            // 清除折叠节点标题高亮
            foreach (var kvp in _gridSections.ToList())
            {
                var (header, _, _, _) = kvp.Value;
                if (header.Label.Background == NodeHighlightBg)
                {
                    header.Label.Background = Brushes.Transparent;
                    header.Label.FontWeight = FontWeights.SemiBold;
                }
            }
        }

        // ==================== 右侧 GRID 点击值 → 左侧 JSON 联动 ====================

        private void OnGridValueClicked(string jsonPath, bool selectPropertyName = false)
        {
            ClearClickHighlights();

            if (_isGridFullscreen || TrySelectEditorPath(jsonPath, selectPropertyName))
                ShowGridPath(jsonPath);
            else
                SetStatus("字段未找到，请检查原文");
        }

        private bool TrySelectEditorPath(string jsonPath, bool selectPropertyName, bool focusEditor = true)
        {
            var segments = ParseJsonPath(jsonPath);
            if (segments.Count == 0 && jsonPath != "root")
                return false;

            byte[] utf8 = Encoding.UTF8.GetBytes(GetEditorText());
            var reader = new Utf8JsonReader(utf8);

            try
            {
                if (!reader.Read() ||
                    !TryFindJsonTokenSpan(ref reader, segments, 0, selectPropertyName, out long byteStart, out int byteLength))
                    return false;

                int characterStart = Encoding.UTF8.GetCharCount(utf8, 0, checked((int)byteStart));
                int characterLength = Encoding.UTF8.GetCharCount(utf8, checked((int)byteStart), byteLength);
                SelectEditorRange(characterStart, characterLength, focusEditor);
                if (!focusEditor && _gridSearchCurrentIndex >= 0)
                    _gridEditorSelection = (characterStart, characterLength);
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static bool TryFindJsonTokenSpan(
            ref Utf8JsonReader reader,
            IReadOnlyList<JsonPathSegment> segments,
            int segmentIndex,
            bool selectPropertyName,
            out long byteStart,
            out int byteLength)
        {
            byteStart = 0;
            byteLength = 0;

            if (segmentIndex >= segments.Count)
                return TryGetCurrentTokenSpan(ref reader, out byteStart, out byteLength);

            if (reader.TokenType == JsonTokenType.StartObject)
            {
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName)
                        return false;

                    string propertyName = reader.GetString() ?? "";
                    long propertyStart = reader.TokenStartIndex;
                    int propertyLength = checked(reader.ValueSpan.Length + 2);
                    bool isTargetProperty = string.Equals(
                        propertyName,
                        segments[segmentIndex].PropertyName,
                        StringComparison.Ordinal);

                    if (!reader.Read())
                        return false;

                    if (isTargetProperty)
                    {
                        if (selectPropertyName && segmentIndex == segments.Count - 1)
                        {
                            byteStart = propertyStart;
                            byteLength = propertyLength;
                            return true;
                        }

                        if (TryFindJsonTokenSpan(
                            ref reader,
                            segments,
                            segmentIndex + 1,
                            selectPropertyName,
                            out byteStart,
                            out byteLength))
                            return true;
                    }
                    else
                    {
                        reader.Skip();
                    }
                }

                return false;
            }

            if (reader.TokenType == JsonTokenType.StartArray)
            {
                int arrayIndex = 0;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    bool isTargetIndex = TryGetArrayIndex(segments[segmentIndex], out int targetIndex) &&
                        targetIndex == arrayIndex;

                    if (isTargetIndex)
                    {
                        if (TryFindJsonTokenSpan(
                            ref reader,
                            segments,
                            segmentIndex + 1,
                            selectPropertyName,
                            out byteStart,
                            out byteLength))
                            return true;
                    }
                    else
                    {
                        reader.Skip();
                    }

                    arrayIndex++;
                }
            }

            return false;
        }

        private static bool TryGetCurrentTokenSpan(
            ref Utf8JsonReader reader,
            out long byteStart,
            out int byteLength)
        {
            byteStart = reader.TokenStartIndex;
            byteLength = reader.TokenType switch
            {
                JsonTokenType.String or JsonTokenType.PropertyName => checked(reader.ValueSpan.Length + 2),
                JsonTokenType.StartObject or JsonTokenType.EndObject or
                JsonTokenType.StartArray or JsonTokenType.EndArray => 1,
                _ => reader.ValueSpan.Length
            };
            return byteLength > 0;
        }

        private void ClearClickHighlights()
        {
            if (_gridEditorSelection is { } span && TxtJsonEditor.SelectionStart == span.start &&
                TxtJsonEditor.SelectionLength == span.length)
                TxtJsonEditor.Select(span.start, 0);
            _gridEditorSelection = null;
        }

        // ==================== 核心：构建嵌套网格 ====================

        private void RebuildGrid()
        {

            if (_lastEditorTextLength > MaxAutoGridSyncCharacters)
            {
                ClearGridState();
                SetStatus($"JSON 较大（约 {_lastEditorTextLength:N0} 字符），已暂停自动同步 数据视图");
                return;
            }

            string json = GetEditorText();
            if (string.IsNullOrWhiteSpace(json)) { ClearGridState(); SetStatus("就绪"); return; }

            try
            {
                var nodes = JsonGridParser.Parse(json);
                ClearGridState();
                _currentNodes = nodes;
                if (_currentNodes.Count > 0)
                    RenderNode(_currentNodes[0], GridContainer, 0);
                SetStatus($"已同步    {Encoding.UTF8.GetByteCount(json) / 1024.0:N1} KB    {json.Count(ch => ch == '\n') + 1:N0} 行");
            }
            catch (JsonException ex)
            {
                ShowJsonFormatError(json, ex, locate: false);
                if (_currentNodes != null)
                {
                    GridContainer.IsEnabled = false;
                    SetStatus(TxtStatus.Text + "，显示上次有效数据");
                }
            }
        }

        private void ApplyAutoFormattedEditorText(string originalText, string formattedText)
        {
            // 相同内容无需重写选区，否则可能在布局尚未恢复时清空着色层。
            if (TxtJsonEditor.Text == formattedText)
                return;

            int selectionStart = Math.Min(TxtJsonEditor.SelectionStart, originalText.Length);
            int selectionEnd = Math.Min(
                TxtJsonEditor.SelectionStart + TxtJsonEditor.SelectionLength,
                originalText.Length);
            int mappedStart = MapJsonTextPosition(originalText, formattedText, selectionStart);
            int mappedEnd = MapJsonTextPosition(originalText, formattedText, selectionEnd);

            CancelEditorSearch();
            ClearSearchHighlights();
            _isUpdatingText = true;
            try
            {
                TxtJsonEditor.BeginChange();
                try
                {
                    TxtJsonEditor.SelectAll();
                    TxtJsonEditor.SelectedText = NormalizeEditorNewLines(formattedText);
                }
                finally
                {
                    TxtJsonEditor.EndChange();
                }

                _lastEditorTextLength = TxtJsonEditor.Text.Length;
            }
            finally
            {
                _isUpdatingText = false;
            }

            SelectEditorRange(mappedStart, Math.Max(0, mappedEnd - mappedStart), focusEditor: false);
            UpdateEditorActions();
        }

        private static int MapJsonTextPosition(string originalText, string formattedText, int originalPosition)
        {
            int targetContentCharacters = CountJsonContentCharacters(originalText, originalPosition);
            if (targetContentCharacters == 0)
                return 0;

            int contentCharacters = 0;
            bool inString = false;
            bool escaped = false;

            for (int i = 0; i < formattedText.Length; i++)
            {
                char ch = formattedText[i];
                bool countsAsContent = inString || !char.IsWhiteSpace(ch);
                UpdateJsonStringState(ch, ref inString, ref escaped);

                if (countsAsContent && ++contentCharacters >= targetContentCharacters)
                    return i + 1;
            }

            return formattedText.Length;
        }

        private static int CountJsonContentCharacters(string text, int length)
        {
            int count = 0;
            bool inString = false;
            bool escaped = false;
            int end = Math.Min(length, text.Length);

            for (int i = 0; i < end; i++)
            {
                char ch = text[i];
                if (inString || !char.IsWhiteSpace(ch))
                    count++;
                UpdateJsonStringState(ch, ref inString, ref escaped);
            }

            return count;
        }

        private static void UpdateJsonStringState(char ch, ref bool inString, ref bool escaped)
        {
            if (!inString)
            {
                if (ch == '"')
                    inString = true;
                return;
            }

            if (escaped)
                escaped = false;
            else if (ch == '\\')
                escaped = true;
            else if (ch == '"')
                inString = false;
        }

        private void ClearGridState()
        {
            CancelGridSearch();
            _gridRoot = default;
            GridContainer.IsEnabled = true;
            GridContainer.ContextMenu.IsOpen = false;
            GridContainer.ContextMenu.Items.Clear();
            ClearClickHighlights();
            TxtGridSearchCount.Text = "";
            ClearGridSearchHighlights();
            ClearGridHighlights();
            GridContainer.Children.Clear();
            _gridSections.Clear();
            _nestedGridSections.Clear();
            _allGridValueTextBlocks.Clear();
            _linkedGridHighlighted.Clear();
            _currentNodes = null;
        }

        private void RebuildGridAfterProgrammaticTextChange(string successStatus)
        {
            _debounceTimer.Stop();
            RefreshGridPreservingState();
            if (_lastEditorTextLength > MaxAutoGridSyncCharacters)
                SetStatus($"{successStatus}，JSON 较大，已暂停自动同步 数据视图");
            else
                SetStatus(successStatus);
        }

        private void RenderNode(JsonGridNode node, Panel container, int depth)
        {
            if (node.IsContainer && node.Children.Count == 0 && !node.HasTable)
            {
                RenderLeafNode(node, container, depth);
                return;
            }
            if (node.JsonPath == "root" && node.IsContainer)
            {
                foreach (var child in node.Children)
                    RenderNode(child, container, depth);
                if (node.HasTable)
                    RenderCollapsibleTable(node, container, depth);
                return;
            }

            if (node.HasTable)
                RenderCollapsibleTable(node, container, depth);
            else if (node.IsContainer)
                RenderCollapsibleObject(node, container, depth);
            else
                RenderLeafNode(node, container, depth);
        }

        private void RenderCollapsibleObject(JsonGridNode node, Panel container, int depth)
        {
            var header = new GridToggleHeader(GetSectionTitle(node), GetSectionCountText(node), depth * 20);
            header.Label.Tag = new GridSearchTarget(node.JsonPath, true, node.Key);

            var contentPanel = new StackPanel { Visibility = Visibility.Collapsed };
            string sectionKey = GetSectionStateKey(false, node);
            _gridSections[sectionKey] = (header, contentPanel, node, false);

            header.MouseLeftButtonUp += (s, e) =>
            {
                if (contentPanel.Visibility == Visibility.Collapsed)
                {
                    contentPanel.Visibility = Visibility.Visible;
                    header.SetExpanded(true);
                    if (contentPanel.Children.Count == 0)
                        foreach (var child in node.Children)
                            RenderNode(child, contentPanel, depth + 1);
                }
                else
                {
                    contentPanel.Visibility = Visibility.Collapsed;
                    header.SetExpanded(false);
                }
                e.Handled = true;
            };

            container.Children.Add(header);
            container.Children.Add(contentPanel);
        }

        private void RenderCollapsibleTable(JsonGridNode node, Panel container, int depth)
        {
            var header = new GridToggleHeader(GetSectionTitle(node), GetSectionCountText(node), depth * 20);
            header.Label.Tag = new GridSearchTarget(node.JsonPath, true, node.Key);

            var contentPanel = new StackPanel { Visibility = Visibility.Collapsed };
            string sectionKey = GetSectionStateKey(true, node);
            _gridSections[sectionKey] = (header, contentPanel, node, true);

            header.MouseLeftButtonUp += (s, e) =>
            {
                if (contentPanel.Visibility == Visibility.Collapsed)
                {
                    contentPanel.Visibility = Visibility.Visible;
                    header.SetExpanded(true);
                    if (contentPanel.Children.Count == 0)
                        RenderTableContent(node, contentPanel, depth, false);
                }
                else
                {
                    contentPanel.Visibility = Visibility.Collapsed;
                    header.SetExpanded(false);
                }
                e.Handled = true;
            };

            container.Children.Add(header);
            container.Children.Add(contentPanel);
        }

        private static string GetSectionTitle(JsonGridNode node)
            => node.Key == "root" ? "数据表格" : node.Key;

        private static string GetSectionCountText(JsonGridNode node)
        {
            if (node.NodeType == "Array")
            {
                int count = node.IsObjectArray || node.IsSimpleArray ? node.DisplayTableRowCount : node.Children.Count;
                return count.ToString();
            }

            if (node.NodeType == "Object")
                return $"{node.Children.Count} 项";

            return "";
        }

        private static string GetCellToggleTitle(JsonGridCell cell)
            => string.IsNullOrEmpty(cell.ColumnName) ? "详情" : cell.ColumnName;

        private static string GetCellToggleCountText(JsonGridCell cell)
        {
            var nested = cell.NestedChildren.FirstOrDefault();
            if (nested == null)
                return "";

            if (nested.NodeType == "Array")
            {
                int count = nested.IsObjectArray || nested.IsSimpleArray ? nested.DisplayTableRowCount : nested.Children.Count;
                return count.ToString();
            }

            return $"{nested.Children.Count} 项";
        }

        // ==================== 全部展开 / 全部折叠 ====================

        private async void BtnExpandAll_Click(object sender, RoutedEventArgs e)
        {
            bool hasCollapsed = true;
            int expandedCount = 0;
            SetStatus("正在分批展开 数据视图...");

            while (hasCollapsed)
            {
                hasCollapsed = false;
                var snapshot = _gridSections.ToList();
                foreach (var kvp in snapshot)
                {
                    var (header, content, node, _) = kvp.Value;
                    if (content.Visibility == Visibility.Collapsed)
                    {
                        hasCollapsed = true;
                        ExpandGridSection(header, content, node);
                        expandedCount++;
                        if (expandedCount % ExpandBatchSize == 0)
                        {
                            SetStatus($"正在分批展开 数据视图...已展开 {expandedCount:N0} 个节点");
                            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
                        }
                    }
                }

                foreach (var section in _nestedGridSections.Values.ToList())
                {
                    if (section.content.Visibility == Visibility.Collapsed)
                    {
                        hasCollapsed = true;
                        ExpandNestedGridSection(section.header, section.content, section.render);
                        expandedCount++;
                        if (expandedCount % ExpandBatchSize == 0)
                        {
                            SetStatus($"正在分批展开 数据视图...已展开 {expandedCount:N0} 个节点");
                            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
                        }
                    }
                }
            }
            SetStatus("📂 已全部展开");
        }

        private void BtnCollapseAll_Click(object sender, RoutedEventArgs e)
        {
            ToggleGridSearchPanel(false);
            foreach (var section in _nestedGridSections.Values.ToList())
            {
                section.content.Visibility = Visibility.Collapsed;
                section.header.SetExpanded(false, false);
            }

            foreach (var kvp in _gridSections.ToList())
            {
                var (header, content, _, _) = kvp.Value;
                content.Visibility = Visibility.Collapsed;
                header.SetExpanded(false, false);
            }
            GridScrollViewer.ScrollToHome();
            SetStatus("📁 已全部折叠");
        }

        // ==================== 叶子节点渲染 ====================

        private void RenderLeafNode(JsonGridNode node, Panel container, int depth)
        {
            var row = new Grid { Margin = new Thickness(depth * 20, 0, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var keyTextBlock = new TextBlock
            {
                Text = node.Key, FontWeight = FontWeights.Normal,
                Foreground = KeyColor, FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = "点击定位到左侧 JSON"
            };
            keyTextBlock.Tag = new GridSearchTarget(node.JsonPath, true, node.Key);
            keyTextBlock.MouseLeftButtonUp += (s, e) =>
            {
                OnGridValueClicked(node.JsonPath, selectPropertyName: true);
                e.Handled = true;
            };
            _allGridValueTextBlocks.Add(keyTextBlock);

            var keyBorder = new Border
            {
                BorderBrush = RowLineColor,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 5, 16, 5),
                Child = keyTextBlock
            };
            Grid.SetColumn(keyBorder, 0);
            row.Children.Add(keyBorder);

            var valTextBlock = new TextBlock
            {
                Text = node.NodeType switch
                {
                    "Object" => "{}",
                    "Array" => "[]",
                    _ => DisplayValue(node.Value, node.NodeType)
                },
                Foreground = node.Value.Length == 0 ? RowNumFg : MakeBrush(node.ValueColor),
                FontFamily = MonoFont,
                FontSize = 13,
                FontStyle = node.NodeType == "Null" ? FontStyles.Italic : FontStyles.Normal,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = node.Value.Length > 0 ? node.Value : "空字符串"
            };
            valTextBlock.Tag = new GridSearchTarget(node.JsonPath, false, node.Value);
            valTextBlock.ToolTipOpening += GridContainer_ToolTipOpening;
            Typography.SetNumeralAlignment(valTextBlock, FontNumeralAlignment.Tabular);
            valTextBlock.MouseLeftButtonUp += (s, e) =>
            {
                OnGridValueClicked(node.JsonPath);
                e.Handled = true;
            };
            _allGridValueTextBlocks.Add(valTextBlock);

            var valBorder = new Border
            {
                BorderBrush = RowLineColor,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 5, 6, 5),
                Child = valTextBlock
            };
            Grid.SetColumn(valBorder, 1);
            row.Children.Add(valBorder);

            // 横向滚动仍供多列表格使用，字段行按可视宽度铺满，分隔线不会长短不一。
            var rowHost = new Border { Child = row, HorizontalAlignment = HorizontalAlignment.Left };
            rowHost.SetBinding(FrameworkElement.WidthProperty, new System.Windows.Data.Binding("ViewportWidth")
            {
                Source = GridScrollViewer,
                Converter = ViewportWidthConverter.Instance
            });
            container.Children.Add(rowHost);
        }

        private void AddLabel(string text, Panel container, int depth, bool isBold)
        {
            container.Children.Add(new TextBlock
            {
                Text = text,
                FontWeight = isBold ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = MakeBrush("#1E40AF"),
                FontSize = 13,
                Margin = new Thickness(depth * 20, 6, 0, 3)
            });
        }

        // ==================== 表格渲染 ====================

        private void RenderTableContent(JsonGridNode node, Panel container, int depth, bool isNested)
        {
            if (CanRenderAsChips(node))
            {
                container.Children.Add(CreateChipsPanel(node, isNested ? 0 : depth, isNested));
                return;
            }

            RenderTable(node, container, depth, isNested);
        }

        /// <summary>短小的原始值数组用标签展示（对应设计稿的 .chips）。</summary>
        private bool CanRenderAsChips(JsonGridNode node)
        {
            if (!node.IsSimpleArray || _isGridEditMode)
                return false;

            if (node.TableRows.Count == 0 || node.TableRows.Count > MaxChipItems)
                return false;

            return node.TableRows.All(row => row.Cells.Count > 0 && !row.Cells[0].IsNested);
        }

        private FrameworkElement CreateChipsPanel(JsonGridNode node, int depth, bool isNested)
        {
            var chips = new WrapPanel
            {
                Margin = new Thickness(depth * 20, 3, 4, 6),
                HorizontalAlignment = HorizontalAlignment.Left,
                MaxWidth = isNested ? 280 : 720
            };

            foreach (var row in node.TableRows)
            {
                var cell = row.Cells[0];
                var chipText = new TextBlock
                {
                    Text = DisplayValue(cell.Value, cell.NodeType),
                    Foreground = cell.NodeType == "Null" || cell.Value.Length == 0 ? RowNumFg : ChipFg,
                    FontStyle = cell.NodeType == "Null" ? FontStyles.Italic : FontStyles.Normal,
                    FontFamily = MonoFont,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 220
                };
                chipText.Tag = new GridSearchTarget(cell.JsonPath, false, cell.Value);
                Typography.SetNumeralAlignment(chipText, FontNumeralAlignment.Tabular);
                _allGridValueTextBlocks.Add(chipText);

                var chip = new Border
                {
                    Background = ChipBg,
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 2, 10, 3),
                    Margin = new Thickness(0, 0, 6, 6),
                    Cursor = Cursors.Hand,
                    ToolTip = cell.Value.Length == 0 ? "空字符串" : cell.Value,
                    Child = chipText
                };
                chip.ToolTipOpening += GridContainer_ToolTipOpening;

                chip.MouseLeftButtonUp += (s, e) =>
                {
                    OnGridValueClicked(cell.JsonPath);
                    e.Handled = true;
                };

                chips.Children.Add(chip);
            }

            return chips;
        }

        private void RenderTable(JsonGridNode node, Panel container, int depth, bool isNested = false)
        {
            if (node.TableColumns.Count == 0 || node.TableRows.Count == 0) return;
            var (rowsToRender, columnsToRender) = GetTablePreviewSize(node);
            if (rowsToRender == 0 || columnsToRender == 0) return;

            var tableHost = new StackPanel
            {
                Margin = isNested ? new Thickness(6, 2, 0, 2) : new Thickness(depth * 20, 2, 4, 8),
                HorizontalAlignment = HorizontalAlignment.Left
            };

            if (_isGridEditMode && !isNested)
                tableHost.Children.Add(CreateEditModeBanner());

            bool[] summableColumns = Array.Empty<bool>();
            bool hasSummaryRow = false;

            // 外层圆角细边框；嵌套表格改为左侧引导线，不再套整框
            var tableBorder = new Border
            {
                BorderBrush = isNested ? NestedGuideColor : BorderColor,
                BorderThickness = isNested ? new Thickness(2, 0, 0, 0) : new Thickness(1),
                CornerRadius = isNested ? new CornerRadius(0) : new CornerRadius(TableCornerRadius),
                Background = Brushes.White,
                SnapsToDevicePixels = true
            };

            var tableGrid = new Grid { Background = Brushes.White };
            // 单元格是直角的，必须按圆角裁剪内容，否则四个角会被方格背景盖出白色缺口
            if (!isNested)
                ApplyRoundedClip(tableGrid, TableCornerRadius - 1);
            tableGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(IndexColumnWidth) });
            for (int i = 0; i < columnsToRender; i++)
                tableGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 100 });
            tableGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < rowsToRender; i++)
                tableGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (hasSummaryRow)
                tableGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var menuBtn = CreateHeaderCell("···", isNested);
            menuBtn.Cursor = Cursors.Hand;
            menuBtn.MouseLeftButtonUp += (s, e) => { ExportNodeToCsv(node); e.Handled = true; };
            menuBtn.ToolTip = "导出此表格的全部行和列为 CSV";
            Grid.SetRow(menuBtn, 0);
            Grid.SetColumn(menuBtn, 0);
            tableGrid.Children.Add(menuBtn);

            for (int c = 0; c < columnsToRender; c++)
            {
                var headerCell = CreateHeaderCell(node.TableColumns[c], isNested);
                Grid.SetRow(headerCell, 0);
                Grid.SetColumn(headerCell, c + 1);
                tableGrid.Children.Add(headerCell);

                if (headerCell.Child is TextBlock headerTb)
                {
                    var firstCell = node.TableRows.Select(row => row.Cells[c]).FirstOrDefault(cell => !cell.IsMissing)
                        ?? node.TableRows[0].Cells[c];
                    headerTb.Tag = new GridSearchTarget(node.IsSimpleArray ? node.JsonPath : firstCell.JsonPath, true, node.TableColumns[c]);
                    headerCell.Tag = headerTb.Tag;
                    _allGridValueTextBlocks.Add(headerTb);
                }
            }

            var summaryCells = new List<TextBlock?>();
            Action refreshSummary = static () => { };

            for (int r = 0; r < rowsToRender; r++)
            {
                var row = node.TableRows[r];
                int gridRow = r + 1;
                bool isLastRow = r == rowsToRender - 1 && !hasSummaryRow;
                Brush rowBackground = r % 2 == 0 ? EvenRowBg : Brushes.White;
                var rowCells = new List<Border>();

                var rowNum = new Border
                {
                    Background = RowNumBg,
                    BorderBrush = RowLineColor,
                    BorderThickness = new Thickness(0, 0, 0, isLastRow ? 0 : 1),
                    Padding = new Thickness(0, 6, 0, 6),
                    Child = new TextBlock
                    {
                        Text = row.Index.ToString(),
                        Foreground = RowNumFg,
                        FontSize = 12,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Top
                    }
                };
                Grid.SetRow(rowNum, gridRow);
                Grid.SetColumn(rowNum, 0);
                tableGrid.Children.Add(rowNum);
                rowCells.Add(rowNum);

                int cellsToRender = Math.Min(row.Cells.Count, columnsToRender);
                for (int c = 0; c < cellsToRender; c++)
                {
                    var cell = row.Cells[c];
                    var cellBorder = new Border
                    {
                        BorderBrush = RowLineColor,
                        BorderThickness = new Thickness(0, 0, 0, isLastRow ? 0 : 1),
                        Padding = cell.IsNested ? new Thickness(12, 4, 12, 4) : new Thickness(12, 6, 12, 6),
                        MinWidth = 100,
                        Background = rowBackground
                    };

                    if (cell.IsNested)
                    {
                        var nestedPanel = new StackPanel();
                        var nestedHeader = new GridToggleHeader(GetCellToggleTitle(cell), GetCellToggleCountText(cell), 0, compact: true);
                        nestedHeader.Label.Tag = new GridSearchTarget(cell.JsonPath, true, cell.ColumnName);
                        var nestedContainer = new StackPanel { Visibility = Visibility.Collapsed };
                        Action renderNested = () =>
                        {
                            foreach (var nestedChild in cell.NestedChildren)
                                RenderNestedContent(nestedChild, nestedContainer);
                        };
                        _nestedGridSections[cell.JsonPath] = (nestedHeader, nestedContainer, renderNested);
                        nestedHeader.MouseLeftButtonUp += (s, e) =>
                        {
                            if (nestedContainer.Visibility == Visibility.Collapsed)
                            {
                                ExpandNestedGridSection(nestedHeader, nestedContainer, renderNested);
                            }
                            else
                            {
                                nestedContainer.Visibility = Visibility.Collapsed;
                                nestedHeader.SetExpanded(false);
                            }
                            e.Handled = true;
                        };
                        nestedPanel.Children.Add(nestedHeader);
                        nestedPanel.Children.Add(nestedContainer);
                        cellBorder.Child = nestedPanel;
                    }
                    else if (_isGridEditMode)
                    {
                        cellBorder.Child = CreateEditableCellTextBox(cell, refreshSummary);
                    }
                    else
                    {
                        cellBorder.Child = CreateReadOnlyCellTextBlock(cell);
                    }
                    if (cellBorder.Child is TextBlock { Tag: GridSearchTarget } valueBlock)
                    {
                        cellBorder.Tag = valueBlock.Tag;
                        cellBorder.Cursor = Cursors.Hand;
                        cellBorder.MouseLeftButtonUp += (_, e) =>
                        {
                            OnGridValueClicked(cell.JsonPath);
                            e.Handled = true;
                        };
                    }

                    Grid.SetRow(cellBorder, gridRow);
                    Grid.SetColumn(cellBorder, c + 1);
                    tableGrid.Children.Add(cellBorder);
                    rowCells.Add(cellBorder);
                }

                // 补齐缺列的行，避免斑马纹与悬停底色断裂
                for (int c = cellsToRender; c < columnsToRender; c++)
                {
                    var filler = new Border
                    {
                        BorderBrush = RowLineColor,
                        BorderThickness = new Thickness(0, 0, 0, isLastRow ? 0 : 1),
                        Padding = new Thickness(12, 6, 12, 6),
                        MinWidth = 100,
                        Background = rowBackground
                    };
                    Grid.SetRow(filler, gridRow);
                    Grid.SetColumn(filler, c + 1);
                    tableGrid.Children.Add(filler);
                    rowCells.Add(filler);
                }

                AttachRowHover(rowCells);
            }

            if (hasSummaryRow)
            {
                int summaryRowIndex = rowsToRender + 1;

                var summaryTitle = new Border
                {
                    Background = SummaryAccentBg,
                    BorderBrush = BorderColor,
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Padding = new Thickness(0, 6, 0, 6),
                    Child = new TextBlock
                    {
                        Text = "Σ",
                        Foreground = SummaryTextColor,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 12,
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                };
                Grid.SetRow(summaryTitle, summaryRowIndex);
                Grid.SetColumn(summaryTitle, 0);
                tableGrid.Children.Add(summaryTitle);

                for (int c = 0; c < columnsToRender; c++)
                {
                    var summaryText = new TextBlock
                    {
                        FontSize = 12,
                        FontFamily = MonoFont,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = SummaryTextColor,
                        VerticalAlignment = VerticalAlignment.Center
                    };

                    var summaryBorder = new Border
                    {
                        Background = SummaryBg,
                        BorderBrush = BorderColor,
                        BorderThickness = new Thickness(0, 1, 0, 0),
                        Padding = new Thickness(12, 6, 12, 6),
                        Child = summaryText
                    };

                    if (c < summableColumns.Length && summableColumns[c])
                    {
                        summaryCells.Add(summaryText);
                    }
                    else
                    {
                        summaryText.Text = "—";
                        summaryText.Opacity = 0.45;
                        summaryCells.Add(null);
                    }

                    Grid.SetRow(summaryBorder, summaryRowIndex);
                    Grid.SetColumn(summaryBorder, c + 1);
                    tableGrid.Children.Add(summaryBorder);
                }

                refreshSummary();
            }

            tableBorder.Child = tableGrid;
            tableHost.Children.Add(tableBorder);
            if (IsTablePreviewLimited(node, rowsToRender, columnsToRender))
                tableHost.Children.Add(CreateTableLimitNotice(node, rowsToRender, columnsToRender));
            container.Children.Add(tableHost);
        }

        /// <summary>按圆角矩形裁剪元素内容，让表格四角与边框圆角对齐。</summary>
        private static void ApplyRoundedClip(FrameworkElement element, double radius)
        {
            void Refresh()
            {
                double width = element.ActualWidth;
                double height = element.ActualHeight;
                if (width <= 0 || height <= 0)
                    return;

                element.Clip = new RectangleGeometry(new Rect(0, 0, width, height), radius, radius);
            }

            element.SizeChanged += (s, e) => Refresh();
        }

        /// <summary>整行悬停高亮（对应设计稿 tr:hover）。</summary>
        private static void AttachRowHover(IReadOnlyList<Border> cells)
        {
            if (cells.Count == 0)
                return;

            var originalBackgrounds = new Brush?[cells.Count];
            for (int i = 0; i < cells.Count; i++)
                originalBackgrounds[i] = cells[i].Background;

            void OnEnter(object sender, MouseEventArgs e)
            {
                foreach (var cell in cells)
                    cell.Background = HoverRowBg;
            }

            void OnLeave(object sender, MouseEventArgs e)
            {
                for (int i = 0; i < cells.Count; i++)
                    cells[i].Background = originalBackgrounds[i] ?? Brushes.Transparent;
            }

            foreach (var cell in cells)
            {
                cell.MouseEnter += OnEnter;
                cell.MouseLeave += OnLeave;
            }
        }

        private (int rowsToRender, int columnsToRender) GetTablePreviewSize(JsonGridNode node)
        {
            int columnsToRender = Math.Min(node.TableColumns.Count, MaxRenderedTableColumns);
            int maxRows = _isGridEditMode ? MaxEditableTableRows : MaxRenderedTableRows;
            int maxRowsByCellCount = Math.Max(1, MaxRenderedTableCells / Math.Max(1, columnsToRender));
            int rowsToRender = Math.Min(node.TableRows.Count, Math.Min(maxRows, maxRowsByCellCount));

            return (rowsToRender, columnsToRender);
        }

        private static bool IsTablePreviewLimited(JsonGridNode node, int renderedRows, int renderedColumns)
        {
            return renderedRows < node.TableRows.Count ||
                renderedRows < node.DisplayTableRowCount ||
                renderedColumns < node.TableColumns.Count ||
                node.IsTableColumnPreviewTruncated;
        }

        private Border CreateTableLimitNotice(JsonGridNode node, int renderedRows, int renderedColumns)
        {
            int totalRows = Math.Max(node.DisplayTableRowCount, node.TableRows.Count);
            string rowText = renderedRows < totalRows
                ? $"已显示前 {renderedRows:N0}/{totalRows:N0} 行"
                : $"已显示 {renderedRows:N0} 行";
            string columnText = node.IsTableColumnPreviewTruncated
                ? $"已显示前 {renderedColumns:N0} 列，更多列未加载预览"
                : renderedColumns < node.TableColumns.Count
                    ? $"已显示前 {renderedColumns:N0}/{node.TableColumns.Count:N0} 列"
                    : $"已显示 {renderedColumns:N0} 列";

            return new Border
            {
                Background = MakeBrush("#F9FAFB"),
                BorderBrush = BorderColor,
                BorderThickness = new Thickness(1, 0, 1, 1),
                CornerRadius = new CornerRadius(0, 0, 8, 8),
                Padding = new Thickness(12, 6, 12, 6),
                Child = new TextBlock
                {
                    Text = $"{rowText}，{columnText}。导出 CSV 包含全部行和列。",
                    Foreground = RowNumFg,
                    FontSize = 12
                }
            };
        }

        private Border CreateEditModeBanner()
        {
            return new Border
            {
                Background = MakeBrush("#FEF3C7"),
                BorderBrush = MakeBrush("#FCD34D"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 6),
                Child = new TextBlock
                {
                    Text = "编辑模式已开启：修改单元格后按 Enter 或移开焦点保存，Esc 可撤销当前编辑。",
                    Foreground = MakeBrush("#92400E"),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap
                }
            };
        }

        private static string DisplayValue(string value, string type)
            => type == "String" && value.Length == 0 ? "空字符串" : value;

        private TextBlock CreateReadOnlyCellTextBlock(JsonGridCell cell)
        {
            if (cell.IsMissing)
                return new TextBlock { Text = "—", Foreground = RowNumFg, ToolTip = "此行没有该字段" };

            var valTb = new TextBlock
            {
                Text = DisplayValue(cell.Value, cell.NodeType),
                Foreground = cell.Value.Length == 0 ? RowNumFg : MakeBrush(cell.ValueColor),
                FontFamily = MonoFont,
                FontSize = 13,
                FontStyle = cell.NodeType == "Null" ? FontStyles.Italic : FontStyles.Normal,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 280,
                Cursor = Cursors.Hand,
                ToolTip = cell.Value.Length == 0 ? "空字符串" : cell.Value
            };
            valTb.Tag = new GridSearchTarget(cell.JsonPath, false, cell.Value);
            valTb.ToolTipOpening += GridContainer_ToolTipOpening;
            Typography.SetNumeralAlignment(valTb, FontNumeralAlignment.Tabular);

            _allGridValueTextBlocks.Add(valTb);
            return valTb;
        }

        private TextBox CreateEditableCellTextBox(JsonGridCell cell, Action refreshSummary)
        {
            var editor = new TextBox
            {
                Text = cell.Value,
                MinWidth = 110,
                MaxWidth = 320,
                Padding = new Thickness(6, 3, 6, 3),
                FontSize = 13,
                FontFamily = MonoFont,
                BorderBrush = EditorBorderBrush,
                BorderThickness = new Thickness(1),
                Background = Brushes.White,
                Foreground = MakeBrush(cell.ValueColor),
                VerticalAlignment = VerticalAlignment.Top,
                VerticalContentAlignment = VerticalAlignment.Top,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                ToolTip = "回车或失去焦点时保存，Esc 撤销当前单元格改动"
            };

            string committedValue = cell.Value;
            bool isInternalUpdate = false;

            void SetEditorTextSafely(string value)
            {
                isInternalUpdate = true;
                editor.Text = value;
                editor.CaretIndex = editor.Text.Length;
                isInternalUpdate = false;
            }

            void RestoreCommittedValue()
            {
                cell.Value = committedValue;
                SetEditorTextSafely(committedValue);
                refreshSummary();
            }

            void CommitEdit()
            {
                if (isInternalUpdate)
                    return;

                string pendingValue = editor.Text;
                if (pendingValue == committedValue)
                    return;

                if (!TryApplyCellEditToEditor(cell, pendingValue, out var normalizedValue, out var errorMessage))
                {
                    MessageBox.Show(errorMessage, "保存失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                    RestoreCommittedValue();
                    return;
                }

                committedValue = normalizedValue;
                cell.Value = normalizedValue;

                if (!string.Equals(editor.Text, normalizedValue, StringComparison.Ordinal))
                    SetEditorTextSafely(normalizedValue);

                refreshSummary();
            }

            editor.TextChanged += (s, e) =>
            {
                if (isInternalUpdate)
                    return;

                cell.Value = editor.Text;
                refreshSummary();
            };

            editor.LostKeyboardFocus += (s, e) => CommitEdit();
            editor.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    CommitEdit();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    RestoreCommittedValue();
                    ExitGridEditMode();
                    e.Handled = true;
                }
            };

            return editor;
        }

        private void UpdateTableSummary(JsonGridNode node, IReadOnlyList<TextBlock?> summaryCells)
        {
            for (int c = 0; c < summaryCells.Count; c++)
            {
                var summaryText = summaryCells[c];
                if (summaryText == null)
                    continue;

                decimal total = 0m;
                bool hasValue = false;

                foreach (var row in node.TableRows)
                {
                    if (c >= row.Cells.Count)
                        continue;

                    if (TryParseDecimalValue(row.Cells[c], out var value))
                    {
                        total += value;
                        hasValue = true;
                    }
                }

                summaryText.Text = hasValue
                    ? total.ToString("0.############################", CultureInfo.InvariantCulture)
                    : "0";
            }
        }

        private static bool ColumnHasNumericValues(JsonGridNode node, int columnIndex)
        {
            bool hasNumber = false;

            foreach (var row in node.TableRows)
            {
                if (columnIndex >= row.Cells.Count)
                    continue;

                var cell = row.Cells[columnIndex];
                if (cell.IsNested)
                    return false;

                if (cell.NodeType == "Number")
                {
                    hasNumber = true;
                    continue;
                }

                if (cell.NodeType == "Null" || string.IsNullOrWhiteSpace(cell.Value) || string.Equals(cell.Value, "null", StringComparison.OrdinalIgnoreCase))
                    continue;

                return false;
            }

            return hasNumber;
        }

        private bool TryApplyCellEditToEditor(JsonGridCell cell, string newValue, out string normalizedValue, out string errorMessage)
        {
            normalizedValue = newValue;
            errorMessage = "";

            JsonNode? rootNode;
            try
            {
                rootNode = JsonNode.Parse(GetEditorText());
            }
            catch (JsonException ex)
            {
                errorMessage = $"左侧 JSON 当前格式无效，无法保存表格编辑：{ex.Message}";
                return false;
            }

            if (rootNode == null)
            {
                errorMessage = "左侧 JSON 为空，无法保存当前编辑。";
                return false;
            }

            var valueNode = CreateJsonNodeForCellInput(cell, newValue, out normalizedValue, out errorMessage);
            if (errorMessage.Length > 0)
                return false;

            if (!TrySetJsonValueByPath(rootNode, cell.JsonPath, valueNode))
            {
                errorMessage = $"未能定位到 JSON 路径：{cell.JsonPath}";
                return false;
            }

            ToggleGridSearchPanel(false);
            SetEditorText(rootNode.ToJsonString(EditorJsonOptions));
            TrySelectEditorPath(cell.JsonPath, false, focusEditor: false);
            SetStatus($"✅ 已更新单元格：{cell.ColumnName}");
            Dispatcher.BeginInvoke(new Action(RefreshGridPreservingState), DispatcherPriority.Background);
            return true;
        }

        private JsonNode? CreateJsonNodeForCellInput(JsonGridCell cell, string newValue, out string normalizedValue, out string errorMessage)
        {
            normalizedValue = newValue;
            errorMessage = "";
            string trimmed = newValue.Trim();

            switch (cell.NodeType)
            {
                case "Number":
                    if (!TryCreateJsonNumberNode(trimmed, out var numberNode))
                    {
                        errorMessage = $"列“{cell.ColumnName}”要求数值格式。";
                        return null;
                    }
                    normalizedValue = trimmed;
                    return numberNode;

                case "True":
                case "False":
                    if (!bool.TryParse(trimmed, out var boolValue))
                    {
                        errorMessage = $"列“{cell.ColumnName}”要求布尔值 true 或 false。";
                        return null;
                    }
                    normalizedValue = boolValue ? "true" : "false";
                    return JsonValue.Create(boolValue);

                case "Null":
                    if (string.IsNullOrWhiteSpace(trimmed) || string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase))
                    {
                        normalizedValue = "null";
                        return null;
                    }

                    if (bool.TryParse(trimmed, out var nullAsBool))
                    {
                        normalizedValue = nullAsBool ? "true" : "false";
                        return JsonValue.Create(nullAsBool);
                    }

                    if (TryCreateJsonNumberNode(trimmed, out var nullNumberNode))
                    {
                        normalizedValue = trimmed;
                        return nullNumberNode;
                    }

                    normalizedValue = newValue;
                    return JsonValue.Create(newValue);

                default:
                    normalizedValue = newValue;
                    return JsonValue.Create(newValue);
            }
        }

        private static bool TryCreateJsonNumberNode(string text, out JsonNode? valueNode)
        {
            valueNode = null;
            try
            {
                valueNode = JsonNode.Parse(text);
                if (valueNode is not JsonValue jsonValue ||
                    jsonValue.GetValueKind() != JsonValueKind.Number)
                {
                    valueNode = null;
                    return false;
                }

                return true;
            }
            catch (JsonException)
            {
                valueNode = null;
                return false;
            }
        }

        private static bool TrySetJsonValueByPath(JsonNode rootNode, string jsonPath, JsonNode? newValue)
        {
            var segments = ParseJsonPath(jsonPath);
            if (segments.Count == 0)
                return false;

            JsonNode? current = rootNode;
            for (int i = 0; i < segments.Count - 1; i++)
            {
                current = TryGetChildNode(current, segments[i]);
                if (current == null)
                    return false;
            }

            var last = segments[^1];
            if (last.PropertyName != null && current is JsonObject jsonObject)
            {
                jsonObject[last.PropertyName] = newValue;
                return true;
            }

            if (current is JsonArray jsonArray &&
                TryGetArrayIndex(last, out var arrayIndex) &&
                arrayIndex >= 0 &&
                arrayIndex < jsonArray.Count)
            {
                jsonArray[arrayIndex] = newValue;
                return true;
            }

            return false;
        }

        private static JsonNode? TryGetChildNode(JsonNode? current, JsonPathSegment segment)
        {
            if (current == null)
                return null;

            if (segment.PropertyName != null && current is JsonObject jsonObject)
                return jsonObject[segment.PropertyName];

            if (current is JsonArray jsonArray && TryGetArrayIndex(segment, out var index))
            {
                if (index >= 0 && index < jsonArray.Count)
                    return jsonArray[index];
            }

            return null;
        }

        private static bool TryGetArrayIndex(JsonPathSegment segment, out int index)
        {
            if (segment.ArrayIndex.HasValue)
            {
                index = segment.ArrayIndex.Value;
                return true;
            }

            return int.TryParse(segment.PropertyName, NumberStyles.Integer, CultureInfo.InvariantCulture, out index);
        }

        private static List<JsonPathSegment> ParseJsonPath(string jsonPath)
        {
            var segments = new List<JsonPathSegment>();
            if (string.IsNullOrWhiteSpace(jsonPath) || jsonPath == "root")
                return segments;

            string path = jsonPath.StartsWith("root/", StringComparison.Ordinal)
                ? jsonPath.Substring(5)
                : jsonPath.TrimStart('/');

            foreach (var rawSegment in path.Split('/', StringSplitOptions.None))
            {
                string segment = UnescapeJsonPathSegment(rawSegment);
                segments.Add(new JsonPathSegment { PropertyName = segment });
            }

            return segments;
        }

        private static string UnescapeJsonPathSegment(string segment)
            => segment.Replace("~1", "/").Replace("~0", "~");

        private static bool TryParseDecimalValue(JsonGridCell cell, out decimal value)
        {
            value = 0m;
            if (cell.IsNested)
                return false;

            if (cell.NodeType != "Number" && !decimal.TryParse(cell.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                return false;

            return decimal.TryParse(cell.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private void RenderNestedContent(JsonGridNode nested, Panel container)
        {
            if (nested.HasTable)
                RenderTableContent(nested, container, 0, true);
            else if (nested.NodeType == "Object")
                foreach (var child in nested.Children) RenderNode(child, container, 0);
            else
                RenderLeafNode(nested, container, 0);
        }

        // ==================== 导出 CSV ====================

        private void ExportNodeToCsv(JsonGridNode node)
        {
            var dlg = new SaveFileDialog
            {
                Filter = "CSV 文件|*.csv",
                FileName = $"{node.Key}_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
                Title = $"导出 {node.Key} 完整表格为 CSV"
            };
            if (dlg.ShowDialog() != true) return;

            try
            {
                SaveTableCsv(node, dlg.FileName);
                SetStatus($"✅ 已导出: {Path.GetFileName(dlg.FileName)}");
                ToastService.Show(this, "CSV 已导出");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"CSV 导出失败：{ex.Message}", "导出失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SaveTableCsv(JsonGridNode node, string fileName)
        {
            // TableRows 和 TableColumns 仅供预览，按路径取得完整数组。
            var array = ResolveField(node.JsonPath).Value;
            string csv = JsonToolService.JsonToCsv(array.GetRawText(), node.Key);
            File.WriteAllText(fileName, csv, new UTF8Encoding(true));
        }

        // ==================== 辅助方法 ====================

        private Border CreateHeaderCell(string text, bool isNested = false)
        {
            bool isMenu = text == "···";
            var textBlock = new TextBlock
            {
                Text = text,
                Foreground = isMenu ? RowNumFg : HeaderFg,
                FontWeight = isMenu ? FontWeights.Normal : FontWeights.SemiBold,
                FontSize = 12,
                HorizontalAlignment = isMenu ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            return new Border
            {
                Background = isNested ? Brushes.Transparent : HeaderBg,
                Padding = isMenu ? new Thickness(0, 6, 0, 6) : new Thickness(12, 6, 12, 6),
                BorderBrush = HeaderBorderColor,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = textBlock
            };
        }

        private static SolidColorBrush MakeBrush(string hex)
            => new((Color)ColorConverter.ConvertFromString(hex)!);

        // ==================== Win32 剪贴板 ====================

        [DllImport("user32.dll")]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);
        [DllImport("user32.dll")]
        private static extern bool CloseClipboard();
        [DllImport("user32.dll")]
        private static extern bool EmptyClipboard();
        [DllImport("user32.dll")]
        private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalLock(IntPtr hMem);
        [DllImport("kernel32.dll")]
        private static extern bool GlobalUnlock(IntPtr hMem);

        private static bool NativeCopy(string text)
        {
            if (!OpenClipboard(IntPtr.Zero)) return false;
            try
            {
                EmptyClipboard();
                var hGlobal = GlobalAlloc(0x0002, (UIntPtr)((text.Length + 1) * 2));
                if (hGlobal == IntPtr.Zero) return false;
                var target = GlobalLock(hGlobal);
                Marshal.Copy(text.ToCharArray(), 0, target, text.Length);
                Marshal.WriteInt16(target, text.Length * 2, 0);
                GlobalUnlock(hGlobal);
                SetClipboardData(13, hGlobal);
                return true;
            }
            finally { CloseClipboard(); }
        }

        private static void GridContainer_ToolTipOpening(object sender, ToolTipEventArgs e)
        {
            if (sender is FrameworkElement { ToolTip: string value } element)
                element.ToolTip = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, MaxWidth = 480 };
        }

        private void BtnClear_Click(object sender, RoutedEventArgs e)
        {
            TxtJsonEditor.Focus();
            TxtJsonEditor.SelectAll();
            TxtJsonEditor.SelectedText = "";
            ToastService.Show(this, "已清空，按 Ctrl+Z 撤销");
        }

        private void BtnCopyCompact_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                CopyText(JsonToolService.Minify(GetEditorText()));
            }
            catch (JsonException ex)
            {
                ShowJsonFormatError(GetEditorText(), ex, locate: true);
            }
        }

        private void CopyText(string value)
        {
            try
            {
                Clipboard.SetText(value);
                ToastService.Show(this, value.Length == 0 ? "已复制空字符串" : "已复制");
            }
            catch (ExternalException)
            {
                ToastService.Show(this, "剪贴板正忙，请重试");
            }
        }

        private void BtnCopyPath_Click(object sender, RoutedEventArgs e) => CopyText(TxtStatus.Text);

        private void ShowGridPath(string path)
        {
            if (!GridContainer.IsEnabled || _currentNodes == null) return;
            var field = ResolveField(path);
            TxtStatus.Text = field.Path;
            BtnCopyPath.Visibility = Visibility.Visible;
        }

        private (string Path, string? Key, JsonElement Value, JsonElement Row, JsonElement Array) ResolveField(string path)
        {
            if (_gridRoot.ValueKind == JsonValueKind.Undefined)
                _gridRoot = JsonElement.Parse(GetEditorText());

            var current = _gridRoot;
            JsonElement parent = default, grandparent = default;
            var display = new StringBuilder("$");
            string? key = null;
            foreach (var segment in ParseJsonPath(path))
            {
                grandparent = parent;
                parent = current;
                if (parent.ValueKind == JsonValueKind.Array)
                {
                    int index = int.Parse(segment.PropertyName!, CultureInfo.InvariantCulture);
                    current = parent[index];
                    display.Append('[').Append(index).Append(']');
                    key = null;
                }
                else
                {
                    key = segment.PropertyName!;
                    current = parent.GetProperty(key);
                    if (key.Length > 0 && !char.IsDigit(key[0]) && key.All(c => char.IsLetterOrDigit(c) || c == '_'))
                        display.Append('.').Append(key);
                    else
                        display.Append('[').Append(JsonSerializer.Serialize(key, EditorJsonOptions)).Append(']');
                }
            }
            return key == null ? (display.ToString(), null, current, current, parent)
                : (display.ToString(), key, current, parent, grandparent);
        }

        private static string CopyValue(JsonElement value)
            => value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();

        private static string ColumnValues(JsonElement array, string? key)
        {
            // 直接从原文读取整列，保留缺失字段的行位置。
            return string.Join(Environment.NewLine, array.EnumerateArray().Select(row =>
            {
                if (key == null) return CopyValue(row);
                return row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key, out var value)
                    ? CopyValue(value) : "";
            }));
        }

        private void GridContainer_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            while (source != null && source != GridContainer)
            {
                if (source is TextBox) return;
                if (source is FrameworkElement { Tag: GridSearchTarget target } && GridContainer.IsEnabled)
                {
                    PrepareCopyMenu(target);
                    return;
                }
                source = source is FrameworkContentElement content ? content.Parent : VisualTreeHelper.GetParent(source);
            }
            e.Handled = true;
        }

        private void PrepareCopyMenu(GridSearchTarget target)
        {
            var menu = GridContainer.ContextMenu;
            menu.Items.Clear();
            var field = ResolveField(target.Path);
            void Add(string label, Func<string> read)
            {
                var item = new MenuItem { Header = label };
                item.Click += (_, _) => CopyText(read());
                menu.Items.Add(item);
            }

            Add("复制值", () => CopyValue(field.Value));
            if (field.Key != null)
            {
                Add("复制字段名", () => field.Key);
                Add("复制键值对", () => JsonSerializer.Serialize(field.Key, EditorJsonOptions) + ": " + field.Value.GetRawText());
            }
            Add("复制 JSONPath", () => field.Path);
            if (field.Array.ValueKind == JsonValueKind.Array)
            {
                menu.Items.Add(new Separator());
                Add("复制当前行 JSON", field.Row.GetRawText);
                Add("复制整列值", () => ColumnValues(field.Array, field.Key));
            }
        }

        // ==================== 格式化 / 压缩 / 校验 ====================

        private void BtnBeautify_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var json = GetEditorText();
                var formatted = BeautifyJsonForEditor(json);
                ToggleSearchPanel(false);
                ToggleGridSearchPanel(false);
                ApplyAutoFormattedEditorText(json, formatted);
                RebuildGridAfterProgrammaticTextChange("✅ 格式化完成");
                ToastService.Show(this, "JSON 格式化完成");
            }
            catch (JsonException ex)
            {
                ShowJsonFormatError(GetEditorText(), ex, locate: true);
            }
        }

        private void BtnMinify_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string compact = JsonToolService.Minify(GetEditorText());
                ToggleSearchPanel(false);
                ToggleGridSearchPanel(false);
                SetEditorText(compact);
                RebuildGridAfterProgrammaticTextChange("✅ 压缩完成");
                ToastService.Show(this, "JSON 压缩完成");
            }
            catch (JsonException ex)
            {
                ShowJsonFormatError(GetEditorText(), ex, locate: true);
            }
        }

        private void BtnValidate_Click(object sender, RoutedEventArgs e)
        {
            string json = GetEditorText();
            var result = JsonToolService.Validate(json);
            if (result.isValid)
            {
                SetStatus("✅ JSON 格式正确");
                ToastService.Show(this, result.message);
                return;
            }

            try
            {
                using var _ = JsonDocument.Parse(json);
            }
            catch (JsonException ex)
            {
                ShowJsonFormatError(json, ex, locate: true);
            }
        }

        // ==================== 文件导入导出 ====================

        private void BtnImportJson_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "JSON 文件|*.json|所有文件|*.*" };
            if (dlg.ShowDialog() == true)
                ImportFile(dlg.FileName);
        }

        private void ContentLayout_DragOver(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            e.Effects = e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 }
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void ContentLayout_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            e.Handled = true;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } paths)
                ImportFile(paths[0]);
        }

        private void ImportFile(string path)
        {
            try
            {
                string content = File.ReadAllText(path);
                LoadDocument(content, fromPaste: false);
                if (_currentNodes != null)
                    SetStatus($"✅ 已导入并自动美化: {Path.GetFileName(path)}");
                ToastService.Show(this, "JSON 已导入并自动美化");
            }
            catch (JsonException ex)
            {
                int line = (int)(ex.LineNumber ?? 0) + 1;
                SetStatus($"导入失败，第 {line} 行格式错误");
                ToastService.Show(this, $"第 {line} 行格式错误，已保留原数据");
            }
            catch (Exception ex)
            {
                SetStatus("❌ 导入失败");
                MessageBox.Show(
                    $"文件读取失败：\n{ex.Message}",
                    "导入失败",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private static string RemoveUtf8Bom(string text)
            => text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;

        private static string BeautifyJsonForEditor(string json)
        {
            using var _ = JsonDocument.Parse(json);

            var sb = new StringBuilder(json.Length + Math.Min(json.Length, 4096));
            int indent = 0;
            bool inString = false;
            bool escaped = false;

            foreach (char ch in json)
            {
                if (inString)
                {
                    sb.Append(ch);
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (ch == '\\')
                    {
                        escaped = true;
                    }
                    else if (ch == '"')
                    {
                        inString = false;
                    }

                    continue;
                }

                if (char.IsWhiteSpace(ch))
                    continue;

                switch (ch)
                {
                    case '"':
                        inString = true;
                        sb.Append(ch);
                        break;

                    case '{':
                    case '[':
                        sb.Append(ch);
                        indent++;
                        AppendNewLineAndIndent(sb, indent);
                        break;

                    case '}':
                    case ']':
                        TrimTrailingIndentLine(sb);
                        indent = Math.Max(0, indent - 1);
                        AppendNewLineAndIndent(sb, indent);
                        sb.Append(ch);
                        break;

                    case ',':
                        sb.Append(ch);
                        AppendNewLineAndIndent(sb, indent);
                        break;

                    case ':':
                        sb.Append(": ");
                        break;

                    default:
                        sb.Append(ch);
                        break;
                }
            }

            return sb.ToString();
        }

        private static void AppendNewLineAndIndent(StringBuilder sb, int indent)
        {
            sb.Append(Environment.NewLine);
            sb.Append(' ', indent * 2);
        }

        private static void TrimTrailingIndentLine(StringBuilder sb)
        {
            int lineBreakLength = Environment.NewLine.Length;
            if (sb.Length < lineBreakLength)
                return;

            int index = sb.Length - 1;
            while (index >= 0 && sb[index] == ' ')
                index--;

            int newLength = index + 1;
            if (newLength >= lineBreakLength &&
                sb.ToString(newLength - lineBreakLength, lineBreakLength) == Environment.NewLine)
            {
                sb.Length = newLength - lineBreakLength;
            }
        }

        private void ShowJsonFormatError(string json, JsonException ex, bool locate)
        {
            int line = (int)(ex.LineNumber ?? 0);
            int start = 0;
            for (int i = 0; i < line; i++)
                start = json.IndexOf('\n', start) + 1;

            int bytes = (int)(ex.BytePositionInLine ?? 0);
            int offset = start;
            int column = 1;
            foreach (var rune in json.AsSpan(start).EnumerateRunes())
            {
                if (bytes < rune.Utf8SequenceLength || rune.Value == '\n') break;
                bytes -= rune.Utf8SequenceLength;
                offset += rune.Utf16SequenceLength;
                column++;
            }
            SetStatus($"格式错误，第 {line + 1} 行，第 {column} 列");
            if (locate)
            {
                ToggleSearchPanel(false);
                ToggleGridSearchPanel(false);
                SelectEditorRange(offset, offset < json.Length && char.IsSurrogatePair(json, offset) ? 2 : 1);
            }
        }

        private void BtnExportJson_Click(object sender, RoutedEventArgs e)
        {
            string text = GetEditorText();
            if (string.IsNullOrWhiteSpace(text)) return;
            var dlg = new SaveFileDialog { Filter = "JSON 文件|*.json", FileName = $"export_{DateTime.Now:yyyyMMdd_HHmmss}.json" };
            if (dlg.ShowDialog() == true)
            {
                File.WriteAllText(dlg.FileName, text, Encoding.UTF8);
                SetStatus("✅ 已导出");
                ToastService.Show(this, "JSON 已导出");
            }
        }

        private void BtnExportCsv_Click(object sender, RoutedEventArgs e)
        {
            string text = GetEditorText();
            if (string.IsNullOrWhiteSpace(text)) return;
            try
            {
                string csv = JsonToolService.JsonToCsv(text);
                var dlg = new SaveFileDialog { Filter = "CSV 文件|*.csv", FileName = $"export_{DateTime.Now:yyyyMMdd_HHmmss}.csv" };
                if (dlg.ShowDialog() == true)
                {
                    File.WriteAllText(dlg.FileName, csv, new UTF8Encoding(true));
                    SetStatus("✅ CSV 已导出");
                    ToastService.Show(this, "CSV 已导出");
                }
            }
            catch (Exception ex) { MessageBox.Show($"CSV 转换失败: {ex.Message}"); }
        }

        private void SetStatus(string msg)
        {
            TxtStatus.Text = msg;
            BtnCopyPath.Visibility = Visibility.Collapsed;
        }
    }
}
