using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace AztecDR;

public partial class MainForm : Form
{
    private TextBox _input = null!;
    private DataGridView _grid = null!;
    private Button _btnDecode = null!;
    private Button _btnClear = null!;
    private Button _btnLoad = null!;
    private Button _btnCopy = null!;
    private Button _btnExport = null!;
    private Button _btnCopyVin = null!;
    private Button _btnClearHistory = null!;
    private CheckBox _autoDecode = null!;
    private Label _status = null!;
    private ListBox _historyList = null!;
    private string _lastVin = "";

    // Indeksy pol wyswietlanych w wynikach (pozostale ukryte).
    // Kolejnosc tutaj = kolejnosc wyswietlania.
    // 7=A numer rej., 8=D.1 marka, 9=D.2 typ, 12=D.3 model, 13=E VIN,
    // 49=P.2 maks. moc, 50=P.3 paliwo, 56=Rok produkcji.
    private static readonly int[] VisibleFieldIndices = { 7, 8, 9, 12, 13, 49, 50, 56 };
    private const int VinFieldIndex   = 13;
    private const int MarkaFieldIndex = 8;
    private const int ModelFieldIndex = 12;
    private const int RegFieldIndex   = 7;
    private const int MaxHistoryItems = 20;

    // Wpis historii - przechowuje juz przefiltrowane pola (etykieta + wartosc)
    // zeby kliknięcie w historie szybko przywrocilo widok bez ponownego dekodowania.
    private sealed class HistoryEntry
    {
        public DateTime Timestamp { get; set; }
        public string Vin    { get; set; } = "";
        public string Marka  { get; set; } = "";
        public string Model  { get; set; } = "";
        public string Reg    { get; set; } = "";
        public List<(string Label, string Value)> Fields { get; set; } = new();

        public override string ToString()
        {
            string brand = string.IsNullOrEmpty(Marka) ? "?" : Marka;
            string mdl   = string.IsNullOrEmpty(Model) ? ""  : " " + Model;
            string vin   = string.IsNullOrEmpty(Vin)   ? "(brak VIN)" : Vin;
            return $"{Timestamp:HH:mm:ss}   {Reg,-10}   {brand}{mdl}   |   {vin}";
        }
    }

    private readonly List<HistoryEntry> _history = new();
    private bool _restoringFromHistory = false;

    public MainForm()
    {
        InitializeComponent();
        Text = "Dekoder Aztec - Polski Dowod Rejestracyjny";
        Width = 1280;
        Height = 760;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9.5f);

        BuildUi();
        _input.Focus();
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(12),
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 70));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // Naglowek
        var header = new Panel { Dock = DockStyle.Fill, Height = 64, Padding = new Padding(0, 0, 0, 8) };
        var title = new Label
        {
            Text = "Dekoder kodu Aztec z polskiego dowodu rejestracyjnego",
            Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(0, 0),
        };
        var hint = new Label
        {
            Text = "Ustaw kursor w polu ponizej i zeskanuj kod Aztec skanerem 2D " +
                   "(skaner zachowuje sie jak klawiatura). Mozesz tez wkleic dane recznie i wcisnac \"Dekoduj\" lub Ctrl+Enter.",
            AutoSize = false,
            Width = 1050,
            Height = 32,
            Location = new Point(0, 28),
            ForeColor = Color.FromArgb(85, 85, 85),
        };
        header.Controls.Add(title);
        header.Controls.Add(hint);
        header.Height = 64;
        root.Controls.Add(header, 0, 0);

        // Input
        var inputGroup = new GroupBox
        {
            Text = "Surowe dane ze skanera (Base64)",
            Dock = DockStyle.Fill,
        };
        _input = new TextBox
        {
            Multiline = true,
            Dock = DockStyle.Fill,
            Font = new Font("Consolas", 10f),
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = false,
            WordWrap = true,
        };
        _input.KeyDown += OnInputKeyDown;
        _input.TextChanged += OnInputTextChanged;
        inputGroup.Controls.Add(_input);
        root.Controls.Add(inputGroup, 0, 1);

        // Pasek przyciskow input
        var btnPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            Height = 38,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(0, 6, 0, 6),
        };
        _btnDecode = new Button { Text = "Dekoduj  (Ctrl+Enter)", Width = 170, Height = 28 };
        _btnClear  = new Button { Text = "Wyczysc",              Width = 100, Height = 28 };
        _btnLoad   = new Button { Text = "Wczytaj z pliku...",   Width = 150, Height = 28 };
        _autoDecode = new CheckBox
        {
            Text = "Automatyczne dekodowanie po skanie",
            Checked = true,
            Width = 280,
            Height = 28,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(40, 4, 0, 0),
        };
        _btnDecode.Click += (_, _) => DecodeNow();
        _btnClear.Click  += OnClear;
        _btnLoad.Click   += OnLoadFromFile;

        btnPanel.Controls.Add(_btnDecode);
        btnPanel.Controls.Add(_btnClear);
        btnPanel.Controls.Add(_btnLoad);
        btnPanel.Controls.Add(_autoDecode);
        btnPanel.Height = 38;
        root.Controls.Add(btnPanel, 0, 2);

        // Output - tabela + panel historii (TableLayoutPanel zamiast SplitContainer,
        // bo SplitContainer ma agresywna walidacje SplitterDistance/MinSize ktora
        // czasem rzuca InvalidOperationException jeszcze przed pokazaniem okna).
        var outputGroup = new GroupBox { Text = "Zdekodowane pola", Dock = DockStyle.Fill };
        var outerPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
        };
        outerPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        outerPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        outerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // wyniki
        outerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 320)); // historia (staly 320px)

        _grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = new Font("Segoe UI", 10f),
        };
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Label", HeaderText = "Pole", FillWeight = 35,
            DefaultCellStyle = new DataGridViewCellStyle { ForeColor = Color.FromArgb(85, 85, 85) },
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Value", HeaderText = "Wartosc", FillWeight = 65,
            DefaultCellStyle = new DataGridViewCellStyle { Font = new Font("Segoe UI", 10f, FontStyle.Bold) },
        });
        outerPanel.Controls.Add(_grid, 0, 0);

        // Panel historii (prawa strona)
        var historyPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(8, 0, 0, 0),
        };
        historyPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        historyPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        historyPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        historyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var historyHeader = new Label
        {
            Text = "Ostatnie skany (kliknij aby przywrocic)",
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Dock = DockStyle.Fill,
            Height = 22,
            ForeColor = Color.FromArgb(60, 60, 60),
        };
        historyPanel.Controls.Add(historyHeader, 0, 0);

        _historyList = new ListBox
        {
            Dock = DockStyle.Fill,
            Font = new Font("Consolas", 9f),
            BorderStyle = BorderStyle.FixedSingle,
            IntegralHeight = false,
        };
        _historyList.SelectedIndexChanged += OnHistorySelected;

        // Menu kontekstowe (prawy przycisk myszy) z opcja kopiowania VIN
        var historyMenu = new ContextMenuStrip();
        var miCopyVin = new ToolStripMenuItem("Kopiuj VIN do schowka")
        {
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
        };
        var miCopyAll = new ToolStripMenuItem("Kopiuj wszystkie pola");
        var miSeparator = new ToolStripSeparator();
        var miRemove = new ToolStripMenuItem("Usun ten wpis z historii");
        miCopyVin.Click += OnHistoryCopyVin;
        miCopyAll.Click += OnHistoryCopyAll;
        miRemove.Click  += OnHistoryRemove;
        historyMenu.Items.Add(miCopyVin);
        historyMenu.Items.Add(miCopyAll);
        historyMenu.Items.Add(miSeparator);
        historyMenu.Items.Add(miRemove);

        // Przy prawym kliknieciu zaznacz pozycje pod kursorem (zeby menu dotyczylo tej, ktora user klikna),
        // a jesli klikniecie poza pozycjami - menu nie pokazuje sie.
        _historyList.MouseDown += (s, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            int idx = _historyList.IndexFromPoint(e.Location);
            if (idx < 0 || idx >= _history.Count) return;
            _historyList.SelectedIndex = idx;
        };
        _historyList.ContextMenuStrip = historyMenu;
        // Otwieraj menu tylko gdy cos jest zaznaczone (i jest to prawdziwy wpis)
        historyMenu.Opening += (s, e) =>
        {
            if (_historyList.SelectedIndex < 0 || _historyList.SelectedIndex >= _history.Count)
            {
                e.Cancel = true;
            }
        };

        historyPanel.Controls.Add(_historyList, 0, 1);

        _btnClearHistory = new Button
        {
            Text = "Wyczysc historie",
            Dock = DockStyle.Fill,
            Height = 28,
            Margin = new Padding(0, 6, 0, 0),
        };
        _btnClearHistory.Click += OnClearHistory;
        historyPanel.Controls.Add(_btnClearHistory, 0, 2);

        outerPanel.Controls.Add(historyPanel, 1, 0);

        var outBtns = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            Height = 38,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(0, 6, 0, 0),
        };
        _btnCopy   = new Button { Text = "Kopiuj wynik",       Width = 130, Height = 28 };
        _btnCopyVin = new Button
        {
            Text = "Kopiuj VIN do schowka",
            Width = 180,
            Height = 28,
            BackColor = Color.FromArgb(46, 125, 50),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
        };
        _btnExport = new Button { Text = "Eksport do pliku...", Width = 160, Height = 28 };
        _btnCopy.Click   += OnCopyOutput;
        _btnCopyVin.Click += OnCopyVin;
        _btnExport.Click += OnExport;
        outBtns.Controls.Add(_btnCopyVin);
        outBtns.Controls.Add(_btnCopy);
        outBtns.Controls.Add(_btnExport);
        outBtns.Height = 38;
        outerPanel.Controls.Add(outBtns, 0, 1);
        outerPanel.SetColumnSpan(outBtns, 2);   // pasek przyciskow rozciaga sie na obie kolumny

        outputGroup.Controls.Add(outerPanel);
        root.Controls.Add(outputGroup, 0, 3);

        // Status bar
        _status = new Label
        {
            Text = "Gotowy. Zeskanuj kod Aztec.",
            Dock = DockStyle.Fill,
            Height = 24,
            Padding = new Padding(4, 4, 4, 4),
            ForeColor = Color.FromArgb(46, 125, 50),
        };
        root.Controls.Add(_status, 0, 4);

        Controls.Add(root);
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Return))
        {
            DecodeNow();
            e.SuppressKeyPress = true;
        }
    }

    private void OnInputTextChanged(object? sender, EventArgs e)
    {
        if (!_autoDecode.Checked) return;
        // Skaner zwykle dodaje Enter/CR/LF na koncu skanu - to jest nasz sygnal.
        var t = _input.Text;
        if (t.Contains('\n') || t.Contains('\r'))
        {
            DecodeNow();
        }
    }

    private void OnClear(object? sender, EventArgs e)
    {
        _input.Clear();
        _grid.Rows.Clear();
        SetStatus("Wyczyszczono.", false);
        _input.Focus();
    }

    private void OnCopyOutput(object? sender, EventArgs e)
    {
        var sb = new StringBuilder();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            sb.AppendLine($"{row.Cells[0].Value}: {row.Cells[1].Value}");
        }
        if (sb.Length == 0) return;
        Clipboard.SetText(sb.ToString());
        SetStatus("Skopiowano wynik do schowka.", false);
    }

    private void OnExport(object? sender, EventArgs e)
    {
        if (_grid.Rows.Count == 0) return;
        using var sfd = new SaveFileDialog
        {
            Title = "Eksport zdekodowanych danych",
            Filter = "Plik tekstowy (*.txt)|*.txt|Plik CSV (*.csv)|*.csv|Plik JSON (*.json)|*.json",
            FileName = "dowod_rejestracyjny",
            DefaultExt = "txt",
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        string ext = Path.GetExtension(sfd.FileName).ToLowerInvariant();
        var sb = new StringBuilder();

        if (ext == ".csv")
        {
            sb.AppendLine("Pole;Wartosc");
            foreach (DataGridViewRow row in _grid.Rows)
            {
                sb.Append('"').Append(row.Cells[0].Value?.ToString()?.Replace("\"", "\"\"")).Append("\";");
                sb.Append('"').Append(row.Cells[1].Value?.ToString()?.Replace("\"", "\"\"")).Append('"');
                sb.AppendLine();
            }
        }
        else if (ext == ".json")
        {
            sb.AppendLine("{");
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                var row = _grid.Rows[i];
                string lbl = row.Cells[0].Value?.ToString() ?? "";
                string val = row.Cells[1].Value?.ToString() ?? "";
                sb.Append("  \"").Append(JsonEscape(lbl)).Append("\": \"").Append(JsonEscape(val)).Append('"');
                if (i < _grid.Rows.Count - 1) sb.Append(',');
                sb.AppendLine();
            }
            sb.AppendLine("}");
        }
        else
        {
            foreach (DataGridViewRow row in _grid.Rows)
            {
                sb.AppendLine($"{row.Cells[0].Value}: {row.Cells[1].Value}");
            }
        }

        File.WriteAllText(sfd.FileName, sb.ToString(), new UTF8Encoding(true));
        SetStatus($"Zapisano: {sfd.FileName}", false);
    }

    private static string JsonEscape(string s) =>
        s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");

    private void OnLoadFromFile(object? sender, EventArgs e)
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Wczytaj plik z kodem Aztec",
            Filter = "Pliki tekstowe (*.txt)|*.txt|Wszystkie pliki (*.*)|*.*",
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            _input.Text = File.ReadAllText(ofd.FileName);
            DecodeNow();
        }
        catch (Exception ex)
        {
            SetStatus("Nie mozna otworzyc pliku: " + ex.Message, true);
        }
    }

    private void DecodeNow()
    {
        string raw = _input.Text.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            _grid.Rows.Clear();
            SetStatus("Brak danych wejsciowych.", true);
            return;
        }

        var res = AztecDecoder.Decode(raw);
        _grid.Rows.Clear();

        if (!res.Ok)
        {
            SetStatus("Blad: " + res.Error, true);
            return;
        }

        // Pokaz tylko wybrane pola (w ustalonej kolejnosci) i zbierz dane do historii.
        _lastVin = "";
        var entry = new HistoryEntry { Timestamp = DateTime.Now };

        foreach (int idx in VisibleFieldIndices)
        {
            if (idx >= res.Fields.Count) continue;
            var f = res.Fields[idx];
            string display = string.IsNullOrEmpty(f.Value) || f.Value == "---"
                ? "(puste)" : f.Value;
            int rowIdx = _grid.Rows.Add(f.Label, display);
            if (string.IsNullOrEmpty(f.Value) || f.Value == "---")
            {
                _grid.Rows[rowIdx].Cells[1].Style.ForeColor = Color.Silver;
                _grid.Rows[rowIdx].Cells[1].Style.Font = new Font("Segoe UI", 10f, FontStyle.Italic);
            }
            entry.Fields.Add((f.Label, display));

            if (idx == VinFieldIndex   && !string.IsNullOrEmpty(f.Value) && f.Value != "---") { _lastVin = f.Value; entry.Vin   = f.Value; }
            if (idx == MarkaFieldIndex && !string.IsNullOrEmpty(f.Value) && f.Value != "---") entry.Marka = f.Value;
            if (idx == ModelFieldIndex && !string.IsNullOrEmpty(f.Value) && f.Value != "---") entry.Model = f.Value;
            if (idx == RegFieldIndex   && !string.IsNullOrEmpty(f.Value) && f.Value != "---") entry.Reg   = f.Value;
        }

        AddToHistory(entry);

        // Auto-copy VIN do schowka
        string vinMsg;
        if (!string.IsNullOrEmpty(_lastVin))
        {
            try
            {
                Clipboard.SetText(_lastVin);
                vinMsg = $"VIN skopiowany do schowka: {_lastVin}";
            }
            catch
            {
                vinMsg = $"VIN: {_lastVin} (nie udalo sie skopiowac do schowka)";
            }
        }
        else
        {
            vinMsg = "Brak numeru VIN w danych";
        }

        // Wyczysc pole wejsciowe i ustaw fokus - gotowe na kolejny skan
        _input.Clear();
        _input.Focus();

        SetStatus($"Zdekodowano. {vinMsg}. Gotowe na kolejny skan.", false);
    }

    private void AddToHistory(HistoryEntry entry)
    {
        // Najnowszy na gorze. Limit MaxHistoryItems.
        _history.Insert(0, entry);
        if (_history.Count > MaxHistoryItems)
        {
            _history.RemoveAt(_history.Count - 1);
        }
        RefreshHistoryList();
    }

    private void RefreshHistoryList()
    {
        _restoringFromHistory = true;
        try
        {
            _historyList.BeginUpdate();
            _historyList.Items.Clear();
            foreach (var h in _history) _historyList.Items.Add(h);
            _historyList.SelectedIndex = -1;
            _historyList.EndUpdate();
        }
        finally
        {
            _restoringFromHistory = false;
        }
    }

    private void OnHistorySelected(object? sender, EventArgs e)
    {
        if (_restoringFromHistory) return;
        int sel = _historyList.SelectedIndex;
        if (sel < 0 || sel >= _history.Count) return;

        var h = _history[sel];
        _grid.Rows.Clear();
        foreach (var (label, value) in h.Fields)
        {
            int rowIdx = _grid.Rows.Add(label, value);
            if (value == "(puste)")
            {
                _grid.Rows[rowIdx].Cells[1].Style.ForeColor = Color.Silver;
                _grid.Rows[rowIdx].Cells[1].Style.Font = new Font("Segoe UI", 10f, FontStyle.Italic);
            }
        }
        _lastVin = h.Vin;
        SetStatus($"Przywrocono z historii: {h.Reg} {h.Marka} {h.Model} (VIN: {(string.IsNullOrEmpty(h.Vin) ? "brak" : h.Vin)})", false);
    }

    private void OnHistoryCopyVin(object? sender, EventArgs e)
    {
        int sel = _historyList.SelectedIndex;
        if (sel < 0 || sel >= _history.Count) return;
        var h = _history[sel];
        if (string.IsNullOrEmpty(h.Vin))
        {
            SetStatus("Wybrany wpis nie ma numeru VIN.", true);
            return;
        }
        try
        {
            Clipboard.SetText(h.Vin);
            _lastVin = h.Vin;
            SetStatus($"Skopiowano VIN do schowka: {h.Vin}  ({h.Reg} {h.Marka} {h.Model})", false);
        }
        catch (Exception ex)
        {
            SetStatus("Nie udalo sie skopiowac do schowka: " + ex.Message, true);
        }
    }

    private void OnHistoryCopyAll(object? sender, EventArgs e)
    {
        int sel = _historyList.SelectedIndex;
        if (sel < 0 || sel >= _history.Count) return;
        var h = _history[sel];
        var sb = new System.Text.StringBuilder();
        foreach (var (label, value) in h.Fields)
        {
            sb.AppendLine($"{label}: {value}");
        }
        if (sb.Length == 0) return;
        try
        {
            Clipboard.SetText(sb.ToString());
            SetStatus($"Skopiowano wszystkie pola wpisu do schowka.", false);
        }
        catch (Exception ex)
        {
            SetStatus("Nie udalo sie skopiowac do schowka: " + ex.Message, true);
        }
    }

    private void OnHistoryRemove(object? sender, EventArgs e)
    {
        int sel = _historyList.SelectedIndex;
        if (sel < 0 || sel >= _history.Count) return;
        _history.RemoveAt(sel);
        RefreshHistoryList();
        SetStatus("Usunieto wpis z historii.", false);
    }

    private void OnClearHistory(object? sender, EventArgs e)
    {
        if (_history.Count == 0) return;
        var dr = MessageBox.Show(this, "Wyczyscic historie ostatnich skanow?",
                                 "Potwierdzenie", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (dr != DialogResult.Yes) return;
        _history.Clear();
        RefreshHistoryList();
        SetStatus("Historia wyczyszczona.", false);
    }

    private void OnCopyVin(object? sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(_lastVin))
        {
            SetStatus("Brak numeru VIN do skopiowania.", true);
            return;
        }
        try
        {
            Clipboard.SetText(_lastVin);
            SetStatus($"Skopiowano VIN do schowka: {_lastVin}", false);
        }
        catch (Exception ex)
        {
            SetStatus("Nie udalo sie skopiowac do schowka: " + ex.Message, true);
        }
    }

    private void SetStatus(string msg, bool error)
    {
        _status.Text = msg;
        _status.ForeColor = error ? Color.FromArgb(198, 40, 40) : Color.FromArgb(46, 125, 50);
        _status.Font = new Font("Segoe UI", 9.5f, error ? FontStyle.Bold : FontStyle.Regular);
    }
}
