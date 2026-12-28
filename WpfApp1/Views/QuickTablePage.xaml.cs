using System.IO;
using System.Windows;
using System.Windows.Controls;
using WpfApp1.Services;

namespace WpfApp1.Views;

public partial class QuickTablePage : Page
{
    private List<QuickTableColumn> _columns = [];
    private string _baseTableName = string.Empty;
    private bool _updatingTableName;
    private bool _tableNameFromInsert;

    public QuickTablePage()
    {
        InitializeComponent();
        _ = new WpfApp1.Behaviors.SmoothWheelScroll(PageScroller);
        CmbAllType.SelectedIndex = 0;
        var settings = ImportSettingsService.Load();
        TxtTablePrefix.Text = settings.QuickTablePrefix;
        CmbDbType.SelectedIndex = settings.DefaultDbType switch
        {
            "SQL Server" => 1,
            "MySQL" => 2,
            "Oracle" => 3,
            _ => 0
        };
        TxtTableName.Text = string.Empty;
    }

    private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        bool stacked = e.NewSize.Width < 880;
        Workspace.MinHeight = stacked ? 950 : 740;
        SettingsWidth.Width = stacked ? new GridLength(0) : new GridLength(1.15, GridUnitType.Star);
        Grid.SetColumn(SettingsCard, stacked ? 0 : 1);
        Grid.SetRow(SettingsCard, stacked ? 1 : 0);
        SourceCard.Margin = new Thickness(0, 0, stacked ? 0 : 12, 12);

        Grid.SetRow(TxtStatus, stacked ? 1 : 0);
        Grid.SetColumn(TxtStatus, stacked ? 0 : 1);
        Grid.SetColumnSpan(TxtStatus, stacked ? 3 : 1);
        TxtStatus.Margin = stacked ? new Thickness(0, 6, 0, 0) : new Thickness(14, 0, 6, 0);
    }

    private void BtnParse_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string input = TxtInsert.Text;
            if (input.Contains('('))
            {
                var parsed = InsertStatementParser.Parse(input);
                _baseTableName = StripIdentifier(InsertStatementParser.ExtractTableName(input));
                ApplyTablePrefix();
                _tableNameFromInsert = true;
                _columns = QuickTableService.InferColumns(parsed.Headers, parsed.Rows);
                TxtStatus.Text = $"已解析 {_columns.Count} 个字段、{parsed.Rows.Count} 行" +
                                 (string.IsNullOrWhiteSpace(parsed.Warning) ? string.Empty : $"；警告：{parsed.Warning}");
            }
            else
            {
                _columns = QuickTableService.ParseFieldList(input);
                TxtStatus.Text = $"已解析 {_columns.Count} 个字段，默认 varchar(1000)" +
                                 (string.IsNullOrWhiteSpace(TxtTableName.Text) ? "，请填写表名" : "");
            }
            ApplyCaseToColumns();
            GridColumns.ItemsSource = _columns;
            TxtOutput.Clear();
            ToastService.Show(this, TxtStatus.Text);
        }
        catch (Exception ex)
        {
            TxtStatus.Text = "解析失败：" + ex.Message;
            MessageBox.Show(ex.Message, "解析失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void TxtInsert_TextChanged(object sender, TextChangedEventArgs e)
    {
        TxtStatus.Text = string.Empty;
        if (_columns.Count == 0) return;
        _columns = [];
        GridColumns.ItemsSource = null;
        if (_tableNameFromInsert) TxtTableName.Clear();
        TxtOutput.Clear();
    }

    private void BtnApplyType_Click(object sender, RoutedEventArgs e)
    {
        ApplySelectedType(showEmptyMessage: true);
    }

    private void BtnApplyLength_Click(object sender, RoutedEventArgs e)
    {
        if (_columns.Count == 0)
        {
            MessageBox.Show("请先解析字段名列表或 INSERT SQL。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!int.TryParse(TxtAllLength.Text.Trim(), out int length) || length <= 0)
        {
            MessageBox.Show("字段长度必须是大于 0 的整数。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtAllLength.Focus();
            return;
        }

        if (!CommitColumnEdits()) return;
        foreach (var column in _columns) column.Length = length;
        GridColumns.Items.Refresh();
        TxtOutput.Clear();
        TxtStatus.Text = $"已将 {_columns.Count} 个字段长度设置为 {length}";
        ToastService.Show(this, TxtStatus.Text);
    }

    private void CmbAllType_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsInitialized) ApplySelectedType(showEmptyMessage: false);
    }

    private void ApplySelectedType(bool showEmptyMessage)
    {
        if (_columns.Count == 0)
        {
            if (showEmptyMessage) MessageBox.Show("请先解析字段名列表或 INSERT SQL。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!CommitColumnEdits()) return;
        string? type = (CmbAllType.SelectedItem as ComboBoxItem)?.Content?.ToString()
                       ?? CmbAllType.SelectedItem?.ToString();
        type = QuickTableService.NormalizeType(type);
        foreach (var column in _columns) column.Type = type;
        GridColumns.Items.Refresh();
        TxtOutput.Clear();
        TxtStatus.Text = $"已将 {_columns.Count} 个字段设置为 {type}";
        if (showEmptyMessage) ToastService.Show(this, TxtStatus.Text);
    }

    private void BtnGenerate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_columns.Count == 0) throw new InvalidOperationException("请先解析字段名列表或 INSERT SQL。");
            if (!CommitColumnEdits()) return;
            string tableName = TxtTableName.Text.Trim();
            int nameStart = tableName.LastIndexOf('.') + 1;
            tableName = tableName[..nameStart] + QuickTableService.ApplyCase(tableName[nameStart..], GetCaseMode(CmbTableCase));
            TxtOutput.Text = QuickTableService.GenerateSql(GetDbType(), tableName,
                _columns, ChkDrop.IsChecked == true, TxtTableComment.Text);
            TxtStatus.Text = $"共 {_columns.Count} 个字段";
            ToastService.Show(this, "建表 SQL 已生成");
        }
        catch (Exception ex)
        {
            TxtOutput.Clear();
            TxtStatus.Text = "生成失败：" + ex.Message;
            MessageBox.Show(ex.Message, "生成 SQL 失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtOutput.Text)) { BtnGenerate_Click(sender, e); }
        if (string.IsNullOrWhiteSpace(TxtOutput.Text)) return;
        try
        {
            Clipboard.SetText(TxtOutput.Text);
            ToastService.Show(this, "SQL 已复制到剪贴板");
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            ToastService.Show(this, "剪贴板暂时不可用，请重试");
        }
    }

    private void BtnExport_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtOutput.Text)) { BtnGenerate_Click(sender, e); }
        if (string.IsNullOrWhiteSpace(TxtOutput.Text)) return;
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "SQL 文件 (*.sql)|*.sql|所有文件 (*.*)|*.*", FileName = "create_table.sql" };
        if (dialog.ShowDialog() == true)
        {
            File.WriteAllText(dialog.FileName, TxtOutput.Text);
            TxtStatus.Text = "已导出：" + dialog.FileName;
            ToastService.Show(this, "建表 SQL 已导出");
        }
    }

    private bool CommitColumnEdits()
    {
        if (GridColumns.CommitEdit(DataGridEditingUnit.Cell, true) &&
            GridColumns.CommitEdit(DataGridEditingUnit.Row, true))
            return true;

        TxtOutput.Clear();
        TxtStatus.Text = "请检查正在编辑的字段值。";
        ToastService.Show(this, TxtStatus.Text);
        return false;
    }

    private void CmbCase_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_columns.Count == 0 || !CommitColumnEdits()) return;
        ApplyCaseToColumns();
        GridColumns.Items.Refresh();
        TxtOutput.Clear();
    }

    private void ApplyCaseToColumns()
    {
        string mode = GetCaseMode(CmbCase);
        foreach (var column in _columns) column.Name = QuickTableService.ApplyCase(column.OriginalName, mode);
    }

    private static string GetCaseMode(ComboBox comboBox) => comboBox.SelectedIndex switch
    {
        1 => "大写",
        2 => "小写",
        _ => "保持原样"
    };

    private void ClearSqlOutput(object sender, RoutedEventArgs e) => TxtOutput?.Clear();

    private SqlGeneratorService.DbType GetDbType() => CmbDbType.SelectedIndex switch
    {
        1 => SqlGeneratorService.DbType.SqlServer,
        2 => SqlGeneratorService.DbType.MySQL,
        3 => SqlGeneratorService.DbType.Oracle,
        _ => SqlGeneratorService.DbType.PostgreSQL
    };

    private static string StripIdentifier(string name) => string.Join('.', name.Split('.', StringSplitOptions.RemoveEmptyEntries)
        .Select(part => part.Trim().Trim('[', ']', '`', '"')));

    private void TxtTableName_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingTableName) return;
        _tableNameFromInsert = false;
        _baseTableName = TxtTableName.Text;
        string prefix = TxtTablePrefix?.Text.Trim() ?? string.Empty;
        int nameStart = _baseTableName.LastIndexOf('.') + 1;
        if (prefix.Length > 0 && _baseTableName[nameStart..].StartsWith(prefix, StringComparison.Ordinal))
            _baseTableName = _baseTableName.Remove(nameStart, prefix.Length);
        TxtOutput?.Clear();
    }

    private void TxtTablePrefix_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyTablePrefix();
    }

    private void BtnSaveTablePrefix_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var settings = ImportSettingsService.Load();
            settings.QuickTablePrefix = TxtTablePrefix.Text.Trim();
            ImportSettingsService.Save(settings);
            TxtTablePrefix.Text = settings.QuickTablePrefix;
            ToastService.Show(this, "表名前缀已保存");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"保存失败：{ex.Message}", "保存表名前缀失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ApplyTablePrefix()
    {
        if (TxtTableName == null) return;
        string prefix = TxtTablePrefix?.Text.Trim() ?? string.Empty;
        int nameStart = _baseTableName.LastIndexOf('.') + 1;
        _updatingTableName = true;
        try
        {
            TxtTableName.Text = string.IsNullOrWhiteSpace(_baseTableName)
                ? string.Empty
                : _baseTableName.Insert(nameStart, prefix);
        }
        finally { _updatingTableName = false; }
        TxtOutput?.Clear();
    }

    private void TxtAllLength_TextChanged(object sender, TextChangedEventArgs e)
    {

    }
}
