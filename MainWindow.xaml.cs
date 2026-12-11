using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace FileViewer;

public partial class MainWindow : Window
{
    private const long MaxFileBytes = 10 * 1024 * 1024; // 10 MB
    private const string FileFilter = "Text files (*.txt;*.csv;*.log;*.md;*.json;*.xml)|*.txt;*.csv;*.log;*.md;*.json;*.xml|All files (*.*)|*.*";

    private sealed record EncodingChoice(string Name, Func<Encoding> Create)
    {
        public override string ToString() => Name;
    }

    private static readonly EncodingChoice[] Encodings =
    {
        new("UTF-8", () => new UTF8Encoding(false)),
        new("UTF-8 with BOM", () => new UTF8Encoding(true)),
        new("UTF-16 LE", () => new UnicodeEncoding(false, true)),
        new("UTF-16 BE", () => new UnicodeEncoding(true, true)),
        new("ANSI (Windows-1252)", () => CodePagesEncodingProvider.Instance.GetEncoding(1252)!),
    };

    private string? _filePath;
    private bool _dirty;
    private bool _loading;

    public MainWindow()
    {
        InitializeComponent();
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        EncodingBox.ItemsSource = Encodings;
        _loading = true;
        EncodingBox.SelectedIndex = 0;
        _loading = false;

        var args = Environment.GetCommandLineArgs();
        if (args.Length > 1)
        {
            // Resolve relative paths against the shell's current directory (e.g. `mypad notes.txt`).
            string path = Path.GetFullPath(args[1]);
            if (File.Exists(path))
                Loaded += (_, _) => OpenFile(path);
            else
                _filePath = path; // like `code newfile.txt`: start empty, file is created on first save
        }

        RestoreWindowState();
        UpdateTitle();
    }

    // ---- Window size/position persistence ----

    private sealed record WindowSettings(double Left, double Top, double Width, double Height, bool Maximized);

    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Mypad", "window.json");

    private void RestoreWindowState()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return;
            var s = System.Text.Json.JsonSerializer.Deserialize<WindowSettings>(File.ReadAllText(SettingsPath));
            if (s == null || s.Width < 200 || s.Height < 150) return;

            // Ignore saved position if it would put the window off-screen (e.g. monitor unplugged).
            var area = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            bool visible = area.IntersectsWith(new Rect(s.Left, s.Top, s.Width, s.Height))
                           && s.Left + s.Width > area.Left + 50 && s.Left < area.Right - 50
                           && s.Top >= area.Top - 10 && s.Top < area.Bottom - 50;

            Width = s.Width;
            Height = s.Height;
            if (visible)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = s.Left;
                Top = s.Top;
            }
            if (s.Maximized) WindowState = WindowState.Maximized;
        }
        catch
        {
            // Corrupt or unreadable settings: fall back to defaults.
        }
    }

    private void SaveWindowState()
    {
        try
        {
            var b = RestoreBounds; // normal-state bounds even when maximized/minimized
            var s = new WindowSettings(b.Left, b.Top, b.Width, b.Height, WindowState == WindowState.Maximized);
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, System.Text.Json.JsonSerializer.Serialize(s));
        }
        catch
        {
            // Not worth bothering the user if settings can't be saved.
        }
    }

    // ---- Commands ----

    private void Open_Executed(object sender, System.Windows.Input.ExecutedRoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return;
        var dlg = new OpenFileDialog { Filter = FileFilter };
        if (dlg.ShowDialog(this) == true) OpenFile(dlg.FileName);
    }

    private void Save_Executed(object sender, System.Windows.Input.ExecutedRoutedEventArgs e) => Save();

    private void SaveAs_Executed(object sender, System.Windows.Input.ExecutedRoutedEventArgs e) => SaveAs();

    // ---- File operations ----

    private void OpenFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Length > MaxFileBytes)
            {
                MessageBox.Show(this,
                    $"This file is too large ({info.Length / 1024.0 / 1024.0:F1} MB). The maximum supported size is {MaxFileBytes / 1024 / 1024} MB.",
                    "File too large", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            LoadWithEncoding(path, null);
            _filePath = path;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open file:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>Reads the file. If <paramref name="forced"/> is null, detects BOM and falls back to UTF-8.</summary>
    private void LoadWithEncoding(string path, Encoding? forced)
    {
        Encoding enc;
        string text;
        if (forced != null)
        {
            text = File.ReadAllText(path, forced);
            enc = forced;
        }
        else
        {
            using var reader = new StreamReader(path, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
            text = reader.ReadToEnd();
            enc = reader.CurrentEncoding;
            SelectEncodingFor(enc, HasBom(path));
        }

        _loading = true;
        Editor.Text = text;
        Editor.CaretIndex = 0;
        Editor.IsUndoEnabled = false;        // clear undo history for the newly loaded file
        Editor.IsUndoEnabled = true;
        _loading = false;
        _dirty = false;
        UpdateTitle();
    }

    private static bool HasBom(string path)
    {
        using var fs = File.OpenRead(path);
        var b = new byte[3];
        int n = fs.Read(b, 0, 3);
        return n >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF;
    }

    private void SelectEncodingFor(Encoding enc, bool utf8Bom)
    {
        int index = enc.CodePage switch
        {
            65001 => utf8Bom ? 1 : 0,
            1200 => 2,
            1201 => 3,
            _ => 0,
        };
        _loading = true;
        EncodingBox.SelectedIndex = index;
        _loading = false;
    }

    private bool Save()
    {
        if (_filePath == null) return SaveAs();
        return WriteTo(_filePath);
    }

    private bool SaveAs()
    {
        var dlg = new SaveFileDialog
        {
            Filter = FileFilter,
            FileName = _filePath != null ? Path.GetFileName(_filePath) : "Untitled.txt",
            InitialDirectory = _filePath != null ? Path.GetDirectoryName(_filePath) : null,
        };
        if (dlg.ShowDialog(this) != true) return false;
        if (!WriteTo(dlg.FileName)) return false;
        _filePath = dlg.FileName;
        UpdateTitle();
        return true;
    }

    private bool WriteTo(string path)
    {
        try
        {
            File.WriteAllText(path, Editor.Text, CurrentEncoding());
            _dirty = false;
            UpdateTitle();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not save file:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private Encoding CurrentEncoding() =>
        (EncodingBox.SelectedItem as EncodingChoice ?? Encodings[0]).Create();

    // ---- Unsaved-changes handling ----

    private bool ConfirmDiscard()
    {
        if (!_dirty) return true;
        var result = MessageBox.Show(this,
            $"Do you want to save changes to {DisplayName()}?",
            "Mypad", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return result switch
        {
            MessageBoxResult.Yes => Save(),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!ConfirmDiscard()) { e.Cancel = true; return; }
        SaveWindowState();
    }

    // ---- Events ----

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            if (ConfirmDiscard()) OpenFile(files[0]);
        }
    }

    private void Editor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _dirty) return;
        _dirty = true;
        UpdateTitle();
    }

    private void EncodingBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _filePath == null) return;

        if (!_dirty)
        {
            // Nothing edited yet: reinterpret the file using the chosen encoding.
            try
            {
                LoadWithEncoding(_filePath, CurrentEncoding());
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not reload file:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        // If dirty, the new encoding is simply used on the next save.
    }

    private string DisplayName() => _filePath != null ? Path.GetFileName(_filePath) : "Untitled";

    private void UpdateTitle() => Title = $"{(_dirty ? "*" : "")}{DisplayName()} - Mypad";
}
