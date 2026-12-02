using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Caderno;

public partial class MainWindow : Window
{
    const double DefaultFontSize = 15, MinFontSize = 11, MaxFontSize = 32;
    const int SummonHotkeyId = 0xCAD;
    static readonly double[] OpacitySteps = [1.0, 0.85, 0.7, 0.55];

    // "- item", "* item", "• item", "1. item", "1) item"
    static readonly Regex ListItem = new(@"^([ \t]*)([-*•]|(\d{1,4})([.)]))([ \t]+)", RegexOptions.Compiled);
    static readonly Regex Word = new(@"\S+", RegexOptions.Compiled);

    readonly NoteStore _store;
    readonly Settings _settings;
    readonly string _settingsFile;
    readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly DispatcherTimer _disarmTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(900) };

    Subject _subject;   // subject of the open note
    Subject _browsing;  // subject shown in the drawer
    Note _note;
    bool _dirty, _loading, _filling, _deleteArmed, _summonKey, _seeThrough;
    IntPtr _handle;

    public MainWindow(NoteStore store, Settings settings, string settingsFile)
    {
        _store = store;
        _settings = settings;
        _settingsFile = settingsFile;
        InitializeComponent();

        _saveTimer.Tick += (_, _) => SaveNow();
        _disarmTimer.Tick += (_, _) => DisarmDelete();
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            SetAlpha(IsActive ? 1 : _settings.InactiveOpacity);
        };

        Topmost = settings.AlwaysOnTop;
        SetFontSize(settings.FontSize, announce: false);
        PlaceWindow();

        _subject = PickStartSubject();
        _browsing = _subject;
        _note = PickStartNote();
        ShowNote(_note);
        UpdatePin();
        UpdateOpacityButton();

        Loaded += (_, _) => FocusEditor();
    }

    // ═════════════ start ═════════════

    Subject PickStartSubject()
    {
        var subjects = _store.Subjects();
        return subjects.FirstOrDefault(s => s.Name == _settings.LastSubject)
            ?? subjects.FirstOrDefault()
            ?? _store.CreateSubject("Geral");
    }

    /// <summary>Same day: continue the last note. A new day: a blank page, which only becomes a file once something is typed.</summary>
    Note PickStartNote()
    {
        if (_settings.LastNote is { } last && File.Exists(last)
            && string.Equals(Path.GetDirectoryName(last), _subject.Folder, StringComparison.OrdinalIgnoreCase)
            && File.GetLastWriteTime(last).Date == DateTime.Today)
        {
            try { return _store.Load(last); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return _store.Draft(_subject, DateTime.Today);
    }

    void PlaceWindow()
    {
        if (_settings is { Left: double left, Top: double top, Width: double width and > 200, Height: double height and > 150 }
            && OnScreen(new Rect(left, top, width, height)))
        {
            Left = left;
            Top = top;
            Width = width;
            Height = height;
            return;
        }
        // first run: a tall column on the right edge, out of the way of slides and video
        var work = SystemParameters.WorkArea;
        Width = 440;
        Height = Math.Min(720, work.Height - 48);
        Left = work.Right - Width - 24;
        Top = work.Top + 24;
    }

    static bool OnScreen(Rect bounds)
    {
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var visible = Rect.Intersect(bounds, screen);
        return !visible.IsEmpty && visible.Width >= 120 && visible.Height >= 60;
    }

    // ═════════════ the open note ═════════════

    void ShowNote(Note note)
    {
        _note = note;
        _loading = true;
        TitleBox.Text = note.Title;
        BodyBox.Text = note.Body;
        _loading = false;
        _dirty = false;

        TitleBox.CaretIndex = TitleBox.Text.Length;
        BodyBox.CaretIndex = BodyBox.Text.Length;
        BodyBox.ScrollToEnd();

        DisarmDelete();
        UpdateHeader();
        UpdateHints();
        UpdateCount();
        SetStatus(note.IsNew ? "PÁGINA NOVA · SALVA SOZINHA" : $"SALVO {Stamp(note.LastWriteUtc.ToLocalTime())}");

        _settings.LastSubject = _subject.Name;
        if (!note.IsNew) _settings.LastNote = note.FilePath;
    }

    bool PageIsBlank => _note.IsNew && string.IsNullOrWhiteSpace(TitleBox.Text) && string.IsNullOrWhiteSpace(BodyBox.Text);

    /// <summary>A blank page has no subject yet: it goes wherever you point.</summary>
    void MoveBlankPageTo(Subject subject)
    {
        if (!PageIsBlank || subject == _subject) return;
        _subject = subject;
        _note = _store.Draft(subject, _note.Date);
        _settings.LastSubject = subject.Name;
        UpdateHeader();
    }

    void UpdateHeader()
    {
        var day = _note.Date.ToString("ddd", CultureInfo.CurrentCulture).TrimEnd('.');
        SubjectButton.Content = $"{_subject.Name}  ·  {day} {_note.Date:dd.MM.yyyy}".ToUpper(CultureInfo.CurrentCulture);
        DeleteButton.Visibility = _note.IsNew ? Visibility.Collapsed : Visibility.Visible;
    }

    void UpdateHints()
    {
        TitleHint.Visibility = TitleBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        BodyHint.Visibility = BodyBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void UpdateCount()
    {
        int words = Word.Matches(BodyBox.Text).Count;
        CountText.Text = words == 1 ? "1 PALAVRA" : $"{words:N0} PALAVRAS";
    }

    void SetStatus(string text, bool alert = false)
    {
        SaveText.Text = text;
        SaveText.Foreground = (Brush)FindResource(alert ? "Alert" : "Ink3");
        if (!alert) SaveText.ToolTip = null;
    }

    static string Stamp(DateTime time) => time.Date == DateTime.Today ? time.ToString("HH:mm") : time.ToString("dd.MM HH:mm");

    void Title_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        UpdateHints();
        Touch();
    }

    void Body_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        UpdateHints();
        UpdateCount();
        Touch();
    }

    void Touch()
    {
        _dirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
        DisarmDelete();
    }

    // ═════════════ saving ═════════════

    /// <summary>Writes the open note if it changed. Runs 0.4 s after you stop typing, and whenever you click outside or close.</summary>
    void SaveNow()
    {
        _saveTimer.Stop();
        if (!_dirty) return;

        _note.Title = TitleBox.Text;
        _note.Body = BodyBox.Text;
        if (_note.IsNew && _note.IsBlank)
        {
            _dirty = false;
            return;
        }

        try
        {
            _store.Save(_note);
            _dirty = false;
            _settings.LastNote = _note.FilePath;
            SetStatus($"SALVO {DateTime.Now:HH:mm}");
            UpdateHeader();
        }
        catch (Exception ex)
        {
            // keep _dirty: the next keystroke, click outside or close tries again
            string copy;
            try { copy = _store.Rescue(_note); }
            catch (Exception) { copy = "não deu para salvar nem a cópia"; }
            SetStatus("NÃO SALVOU · TENTA DE NOVO AO DIGITAR", alert: true);
            SaveText.ToolTip = $"{ex.Message}\n\nCópia de segurança: {copy}";
        }
    }

    /// <summary>Saves the note and the window state. Used on close, on Windows shutdown and after an unexpected error.</summary>
    public void Flush()
    {
        SaveNow();
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (!bounds.IsEmpty)
        {
            _settings.Left = bounds.Left;
            _settings.Top = bounds.Top;
            _settings.Width = bounds.Width;
            _settings.Height = bounds.Height;
        }
        _settings.Save(_settingsFile);
    }

    void ReloadIfChangedOutside()
    {
        if (_dirty || _note.IsNew || !File.Exists(_note.FilePath)) return;
        if (File.GetLastWriteTimeUtc(_note.FilePath) == _note.LastWriteUtc) return;
        try
        {
            int caret = BodyBox.CaretIndex;
            ShowNote(_store.Load(_note.FilePath));
            BodyBox.CaretIndex = Math.Min(caret, BodyBox.Text.Length);
            SetStatus("ATUALIZADO · MUDOU EM OUTRO PROGRAMA");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ═════════════ new page, delete ═════════════

    void NewNote()
    {
        var subject = Sheet.Visibility == Visibility.Visible ? _browsing : _subject;
        SaveNow();
        _subject = subject;
        ShowNote(_store.Draft(subject, DateTime.Today));
        CloseDrawer(focusEditor: false);
        TitleBox.Focus();
    }

    void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_note.IsNew) return;
        if (!_deleteArmed)
        {
            // two clicks, the second within 4 seconds
            _deleteArmed = true;
            DeleteButton.Content = "CLIQUE DE NOVO PARA EXCLUIR";
            DeleteButton.Foreground = (Brush)FindResource("Alert");
            _disarmTimer.Start();
            return;
        }

        DisarmDelete();
        _saveTimer.Stop();
        _dirty = false;
        try
        {
            _store.Delete(_note);
        }
        catch (Exception ex)
        {
            SetStatus("NÃO DEU PARA EXCLUIR", alert: true);
            SaveText.ToolTip = ex.Message;
            return;
        }
        _settings.LastNote = null;
        ShowNote(_store.Draft(_subject, DateTime.Today));
        SetStatus("AULA FOI PARA A LIXEIRA");
    }

    void DisarmDelete()
    {
        _disarmTimer.Stop();
        if (!_deleteArmed) return;
        _deleteArmed = false;
        DeleteButton.Content = "EXCLUIR";
        DeleteButton.ClearValue(ForegroundProperty);
    }

    // ═════════════ typing helpers ═════════════

    void Title_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Down)) return;
        BodyBox.Focus();
        BodyBox.CaretIndex = 0;
        e.Handled = true;
    }

    void Body_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Up && Keyboard.Modifiers == ModifierKeys.None
            && BodyBox.GetLineIndexFromCharacterIndex(BodyBox.CaretIndex) <= 0)
        {
            TitleBox.Focus();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && BodyBox.SelectionLength == 0)
            e.Handled = ContinueList();
    }

    /// <summary>Enter on a "- item" line starts the next item; Enter on an empty item ends the list.</summary>
    bool ContinueList()
    {
        var text = BodyBox.Text;
        int caret = BodyBox.CaretIndex;
        int lineStart = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        var before = text[lineStart..caret];
        var match = ListItem.Match(before);
        if (!match.Success) return false;

        int lineEnd = text.IndexOf('\n', caret);
        var after = text[caret..(lineEnd < 0 ? text.Length : lineEnd)];
        if (match.Length == before.Length && string.IsNullOrWhiteSpace(after))
        {
            BodyBox.Select(lineStart, caret - lineStart);
            BodyBox.SelectedText = "";
            BodyBox.Select(lineStart, 0);
            return true;
        }

        var marker = match.Groups[3].Success && int.TryParse(match.Groups[3].Value, out int number)
            ? $"{number + 1}{match.Groups[4].Value}"
            : match.Groups[2].Value;
        var next = Environment.NewLine + match.Groups[1].Value + marker + match.Groups[5].Value;
        BodyBox.SelectedText = next;
        BodyBox.Select(caret + next.Length, 0);
        return true;
    }

    void InsertTime()
    {
        BodyBox.Focus();
        var stamp = $"[{DateTime.Now:HH:mm}] ";
        int at = BodyBox.SelectionStart;
        BodyBox.SelectedText = stamp;
        BodyBox.Select(at + stamp.Length, 0);
    }

    void SetFontSize(double size, bool announce = true)
    {
        size = Math.Clamp(Math.Round(size), MinFontSize, MaxFontSize);
        BodyBox.FontSize = size;
        BodyHint.FontSize = size;
        TextBlock.SetLineHeight(BodyBox, Math.Round(size * 1.55));
        TextBlock.SetLineStackingStrategy(BodyBox, LineStackingStrategy.BlockLineHeight);
        _settings.FontSize = size;
        if (announce) SetStatus($"LETRA {size:0}");
    }

    void FocusEditor()
    {
        if (TitleBox.Text.Length == 0 && BodyBox.Text.Length == 0) TitleBox.Focus();
        else BodyBox.Focus();
    }

    // ═════════════ drawer ═════════════

    void ToggleDrawer()
    {
        if (Sheet.Visibility == Visibility.Visible) CloseDrawer();
        else OpenDrawer();
    }

    void OpenDrawer()
    {
        SaveNow();
        _browsing = _subject;
        FillSubjects();
        FitDrawer();
        Sheet.Visibility = Visibility.Visible;
        // keyboard: start on the open class, so ↑ ↓ and Enter switch classes
        Dispatcher.BeginInvoke(() => FocusSelected(NotesList.Items.Count > 0 ? NotesList : SubjectsList), DispatcherPriority.Loaded);
    }

    void CloseDrawer(bool focusEditor = true)
    {
        if (Sheet.Visibility != Visibility.Visible) return;
        Sheet.Visibility = Visibility.Collapsed;
        HideNewSubject();
        _browsing = _subject;
        if (focusEditor) FocusEditor();
    }

    void FitDrawer() => Drawer.Width = Math.Max(220, Math.Min(320, ActualWidth - 56));

    static void FocusSelected(ListBox list)
    {
        if (list.Items.Count == 0) return;
        int index = Math.Max(list.SelectedIndex, 0);
        list.ScrollIntoView(list.Items[index]);
        if (list.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem item) item.Focus();
        else list.Focus();
    }

    void FillSubjects()
    {
        var rows = _store.Subjects().Select(s => new SubjectRow(s, _store.Count(s))).ToList();
        _filling = true;
        SubjectsList.ItemsSource = rows;
        SubjectsList.SelectedItem = rows.FirstOrDefault(r => r.Subject.Folder == _browsing.Folder);
        _filling = false;
        FillNotes();
    }

    void FillNotes()
    {
        var rows = _store.Notes(_browsing)
            .Select(n => new NoteRow(n.FilePath, n.Date.ToString("dd.MM"), n.Title.Trim().Length > 0 ? n.Title.Trim() : "Sem título"))
            .ToList();
        _filling = true;
        NotesList.ItemsSource = rows;
        NotesList.SelectedItem = rows.FirstOrDefault(r => string.Equals(r.Path, _note.FilePath, StringComparison.OrdinalIgnoreCase));
        _filling = false;
        NotesHeader.Text = "  AULAS · " + _browsing.Name.ToUpper(CultureInfo.CurrentCulture);
        NotesEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Subjects_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || SubjectsList.SelectedItem is not SubjectRow row) return;
        _browsing = row.Subject;
        MoveBlankPageTo(row.Subject);
        FillNotes();
    }

    void Notes_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(NotesList, source) is ListBoxItem { DataContext: NoteRow row })
            OpenNote(row);
    }

    void Notes_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || NotesList.SelectedItem is not NoteRow row) return;
        OpenNote(row);
        e.Handled = true;
    }

    void OpenNote(NoteRow row)
    {
        if (!string.Equals(row.Path, _note.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            Note note;
            try { note = _store.Load(row.Path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                FillNotes(); // it vanished in the meantime
                return;
            }
            SaveNow();
            _subject = _browsing;
            ShowNote(note);
        }
        CloseDrawer();
    }

    void AddSubject_Click(object sender, RoutedEventArgs e)
    {
        NewSubjectBox.Text = "";
        NewSubjectHelp.Text = "ENTER CRIA · ESC CANCELA";
        NewSubjectPanel.Visibility = Visibility.Visible;
        NewSubjectBox.Focus();
    }

    void NewSubjectBox_TextChanged(object sender, TextChangedEventArgs e) =>
        NewSubjectHint.Visibility = NewSubjectBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    void NewSubjectBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (NoteStore.CleanName(NewSubjectBox.Text, 60).Length == 0) return;

        Subject subject;
        try { subject = _store.CreateSubject(NewSubjectBox.Text); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            NewSubjectHelp.Text = "NÃO DEU PARA CRIAR: " + ex.Message.ToUpper(CultureInfo.CurrentCulture);
            return;
        }
        HideNewSubject();
        _browsing = subject;
        MoveBlankPageTo(subject);
        FillSubjects();
        SubjectsList.Focus();
    }

    void HideNewSubject() => NewSubjectPanel.Visibility = Visibility.Collapsed;

    void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = Directory.Exists(_browsing.Folder) ? _browsing.Folder : _store.Root;
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }

    void Scrim_MouseDown(object sender, MouseButtonEventArgs e) => CloseDrawer();

    void Window_SizeChanged(object sender, SizeChangedEventArgs e) => FitDrawer();

    // ═════════════ always on top, transparency ═════════════

    void TogglePin()
    {
        Topmost = !Topmost;
        _settings.AlwaysOnTop = Topmost;
        UpdatePin();
        SetStatus(Topmost ? "FIXADO POR CIMA DAS OUTRAS JANELAS" : "SOLTO · OUTRAS JANELAS PODEM COBRIR");
    }

    void UpdatePin()
    {
        PinButton.Content = Topmost ? "" : "";
        PinButton.Foreground = (Brush)FindResource(Topmost ? "InkStrong" : "Ink3");
        PinButton.ToolTip = Topmost
            ? "Fixado: fica por cima mesmo quando você clica em outra janela · Ctrl+P solta"
            : "Solto: outras janelas podem cobrir · Ctrl+P fixa por cima";
    }

    void Opacity_Click(object sender, RoutedEventArgs e)
    {
        int i = Array.IndexOf(OpacitySteps, _settings.InactiveOpacity);
        _settings.InactiveOpacity = OpacitySteps[(i + 1) % OpacitySteps.Length];
        UpdateOpacityButton();
        // the transparency only shows while you are in another window, so preview it for a moment
        SetAlpha(_settings.InactiveOpacity);
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    void UpdateOpacityButton()
    {
        OpacityButton.Content = $"{_settings.InactiveOpacity * 100:0}%";
        OpacityButton.ToolTip = _settings.InactiveOpacity >= 1
            ? "Quando você clica fora, o caderno continua sólido · clique para deixar transparente"
            : $"Quando você clica fora, o caderno fica {_settings.InactiveOpacity * 100:0}% visível · clique para mudar";
    }

    // ═════════════ window ═════════════

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _handle = new WindowInteropHelper(this).Handle;
        NativeWindow.Apply(this);
        HwndSource.FromHwnd(_handle)?.AddHook(WndProc);
        _summonKey = NativeWindow.RegisterSummonKey(_handle, SummonHotkeyId);
        if (!_summonKey) SummonText.Text = "Atalho ocupado por outro programa";
    }

    IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == NativeWindow.HotkeyMessage && wParam.ToInt32() == SummonHotkeyId)
        {
            Summon();
            handled = true;
        }
        else if (_seeThrough && NativeWindow.KeepLayered(message, wParam, lParam))
        {
            handled = true;
        }
        return IntPtr.Zero;
    }

    void SetAlpha(double opacity)
    {
        _seeThrough = opacity < 1;
        NativeWindow.SetAlpha(_handle, opacity);
    }

    /// <summary>Ctrl+Alt+N from any window: the notebook comes back with the cursor in the text.</summary>
    void Summon()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        if (Sheet.Visibility != Visibility.Visible) FocusEditor();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        _previewTimer.Stop();
        SetAlpha(1);
        ReloadIfChangedOutside();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        // clicking the slides or the video is a good moment to save
        Flush();
        SetAlpha(_settings.InactiveOpacity);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        // maximized, the window spills slightly past the screen; the margin makes up for it
        Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        Flush();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_summonKey) NativeWindow.UnregisterSummonKey(_handle, SummonHotkeyId);
        base.OnClosed(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool drawer = Sheet.Visibility == Visibility.Visible;

        if (key == Key.Escape && drawer)
        {
            if (NewSubjectPanel.Visibility == Visibility.Visible)
            {
                HideNewSubject();
                SubjectsList.Focus();
            }
            else CloseDrawer();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (key)
        {
            case Key.N: NewNote(); break;
            case Key.T when !drawer: InsertTime(); break;
            case Key.L: ToggleDrawer(); break;
            case Key.P: TogglePin(); break;
            case Key.S:
                SaveNow();
                if (!_note.IsNew && !_dirty) SetStatus($"SALVO {Stamp(_note.LastWriteUtc.ToLocalTime())}");
                break;
            case Key.OemPlus or Key.Add: SetFontSize(BodyBox.FontSize + 1); break;
            case Key.OemMinus or Key.Subtract: SetFontSize(BodyBox.FontSize - 1); break;
            case Key.D0 or Key.NumPad0: SetFontSize(DefaultFontSize); break;
            default: return;
        }
        e.Handled = true;
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        SetFontSize(BodyBox.FontSize + Math.Sign(e.Delta));
        e.Handled = true;
    }

    void ListButton_Click(object sender, RoutedEventArgs e) => ToggleDrawer();
    void SubjectButton_Click(object sender, RoutedEventArgs e) => OpenDrawer();
    void NewNote_Click(object sender, RoutedEventArgs e) => NewNote();
    void Pin_Click(object sender, RoutedEventArgs e) => TogglePin();
    void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
