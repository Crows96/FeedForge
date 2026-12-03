namespace FeedForge;

/// <summary>
/// Главное окно: слева список сетей, справа настройки выбранной сети, её источники и журнал.
/// Настройки каждой сети сохраняются сразу при изменении. Старт обрабатывает отмеченные сети:
/// проверка актуальности → кэш исходных файлов → конвертация (пока в Excel; сборка JSON появится на шаге 3).
/// </summary>
public sealed class NetworksForm : Form
{
    private AppStorage store;
    private SourceCache cache;
    private CancellationTokenSource? cts;
    private bool applying;
    private bool busy;
    private NetworkConfig? current;
    private FlowLayoutPanel? rowTypePrefix;
    private string? formatShownFor;
    private SettingsCard? cardRussia;
    private readonly Label lblFormat = new() { AutoSize = true, ForeColor = Color.FromArgb(110, 110, 110), Margin = new Padding(3, 0, 3, 2), Visible = false };
    private readonly CheckBox chkShowAll = new() { Text = "Показать все настройки", AutoSize = true, Visible = false };
    private RecodeOptions recode = RecodeOptions.Default;
    private readonly Dictionary<string, string> freshness = new();

    // ---- верхняя панель
    private readonly ToolButton btnStart = new() { Text = "Старт", Glyph = "\uE768", Fallback = "▶ ", Primary = true };
    private readonly ToolButton btnStop = new() { Text = "Стоп", Glyph = "\uE71A", Fallback = "■ ", Enabled = false };
    private readonly ToolButton btnAdd = new() { Text = "Сеть", Glyph = "\uE710", Fallback = "+ " };
    private readonly ToolButton btnEdit = new() { Text = "Изменить", Glyph = "\uE70F" };
    private readonly ToolButton btnDelete = new() { Text = "Удалить", Glyph = "\uE74D" };
    private readonly ToolButton btnSettings = new() { Text = "Настройки", Glyph = "\uE713" };
    private readonly ToolButton btnOld = new() { Text = "JSON → Excel", Glyph = "\uE80A", Fallback = "▦ " };
    private readonly ToolButton btnPreview = new() { Text = "Предрасчёт", Glyph = "\uE8EF", Fallback = "∑ " };
    private readonly ToolButton btnAnalyze = new() { Text = "Анализ сети", Glyph = "\uE721", Fallback = "⌕ " };

    /// <summary>Json — собрать сокращённый JSON; Preview — только посчитать, что получится; Excel — выгрузка в Excel с картинками (локально).</summary>
    private enum RunKind { Json, Excel, Preview, Analyze }
    private readonly ToolButton btnS3Nets = new() { Text = "Сети из S3", Glyph = "\uE753", Fallback = "↓ " };
    private readonly SplitContainer split = new();

    // ---- список
    private readonly ListView list = new()
    {
        View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, MultiSelect = false,
        Dock = DockStyle.Fill, GridLines = false, ShowItemToolTips = true
    };

    // ---- списки сетей
    private readonly ComboBox cmbList = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
    private readonly ToolButton btnLists = new() { Glyph = "\uE712", Fallback = "…" };
    private CheckState allState = CheckState.Unchecked;   // состояние общей галочки в шапке таблицы
    private readonly Label lblEmpty = new() { AutoSize = false, TextAlign = ContentAlignment.TopCenter, ForeColor = SystemColors.GrayText, Visible = false };
    private readonly ToolTip tips = new() { InitialDelay = 500, ShowAlways = true };
    private readonly Panel bottomPanel = new() { Dock = DockStyle.Bottom, Height = 34, Padding = new Padding(6, 4, 6, 4) };
    private readonly Panel progressRowPanel = new() { Dock = DockStyle.Top, Height = 26, Visible = false };
    private readonly ContextMenuStrip menuNet = new();
    private readonly ContextMenuStrip menuListsBtn = new();

    // ---- вкладки
    private readonly TabControl tabs = new() { Dock = DockStyle.Fill };
    private readonly TabPage tabSettings = new("Настройки");
    private readonly TabPage tabSources = new("Источники");
    private readonly TabPage tabLog = new("Журнал");
    private readonly Button btnEditSource = new() { Text = "Изменить источник...", AutoSize = true };
    private readonly ListBox lstSources = new() { Dock = DockStyle.Fill, HorizontalScrollbar = true };
    private readonly TextBox log = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
        Font = new Font("Consolas", 9F)
    };

    // ---- настройки сети
    private readonly NumericUpDown numSpread = new() { DecimalPlaces = 1, Minimum = 0, Maximum = 1000, Width = 70 };
    private readonly ComboBox cmbPreset = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 460 };
    private readonly Label lblPresetHint = new()
    {
        AutoSize = true, MaximumSize = new Size(480, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 2, 3, 8)
    };
    private readonly FlowLayoutPanel advPanel = new()
    {
        AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0), Visible = false
    };
    private readonly CheckBox chkPreferPromo = new() { Text = "Сначала акционные: если их не хватает до лимита, добираются обычные", AutoSize = true };
    private readonly FlowLayoutPanel selPanel = new()
    {
        AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0), Visible = false
    };
    private readonly TabPage tabErrors = new("Ошибки");
    private readonly ListView lstErrors = new()
    {
        View = View.Details, FullRowSelect = true, GridLines = true, HideSelection = false, Dock = DockStyle.Fill
    };
    private readonly CheckBox chkSpreadOff = new() { Text = "Не проверять разброс цен (у каждого каталога своя цена)", AutoSize = true };
    private readonly NumericUpDown numCatalogDays = new() { Minimum = 0, Maximum = 60, Width = 70 };
    private readonly NumericUpDown numYmlDays = new() { Minimum = 1, Maximum = 60, Width = 70 };
    private readonly NumericUpDown numStaleNet = new() { Minimum = 0, Maximum = 365, Width = 70 };
    private readonly Label lblStaleNetHint = new() { AutoSize = true };
    private readonly TextBox txtYmlConditions = new()
    {
        Multiline = true, Width = 460, Height = 62, ScrollBars = ScrollBars.Vertical, PlaceholderText = "Пусто — стандартный текст условий"
    };
    private readonly ComboBox cmbPrice = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly ComboBox cmbTypePrefix = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
    private readonly CheckBox chkShop = new() { Text = "Фильтр по охвату магазинов, не менее %:", AutoSize = true };
    private readonly NumericUpDown numShop = new() { Minimum = 1, Maximum = 100, Width = 70 };
    private readonly ComboBox cmbGeo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 440 };
    private readonly CheckBox chkSubject = new() { Text = "Регион — субъект РФ (область, край, республика) по справочнику", AutoSize = true };
    private readonly CheckBox chkPromo = new() { Text = "Только акционные офферы (с ключом price_old)", AutoSize = true };
    private readonly CheckBox chkMerge = new() { Text = "Собирать только уникальные товары", AutoSize = true };
    private FlowLayoutPanel? settingsPanel;
    private SettingsCard? cardS3, cardGeo;
    private readonly List<SettingsCard> cards = new();
    private FlowLayoutPanel? rowCatalogDays;   // строка «Срок действия каталогов» (в общем каталоге скрыта)
    private readonly CheckBox chkCombine = new() { Text = "Объединить файлы сети в один результат", AutoSize = true };
    private readonly Label lblCombineHint = new()
    {
        AutoSize = true, MaximumSize = new Size(480, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(22, 0, 3, 6)
    };
    private readonly CheckBox chkRepeats = new() { Text = "Разрешить повторы товара в разных каталогах", AutoSize = true };
    private readonly Label lblRepeatsHint = new()
    {
        AutoSize = true, MaximumSize = new Size(480, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(22, 0, 3, 6),
        Text = "Включено: товар попадает в каждый каталог (магазин или регион), где он есть, — например, одно и то же молоко в каталогах разных магазинов. " +
               "Выключено: товар остаётся только в одном каталоге, где пока меньше всего офферов, и лимит тратится на разные товары; " +
               "но тогда режим «Как в исходных файлах» уже не сохраняет исходное разбиение по каталогам."
    };
    private readonly CheckBox chkUpload = new() { Text = "Загружать JSON на S3 (исходящее подключение)", AutoSize = true };
    private readonly CheckBox chkExcludeSmall = new() { Text = "Исключать офферы с картинкой меньше 400 px (иначе остаются как есть)", AutoSize = true };
    private readonly TabPage tabHistory = new("История");
    private readonly ListView lstHistory = new()
    {
        View = View.Details, FullRowSelect = true, GridLines = true, HideSelection = false, Dock = DockStyle.Fill
    };
    private readonly CheckBox chkImagesS3 = new() { Text = "Сжимать картинки и класть на S3, подставляя ссылки в JSON", AutoSize = true };
    private readonly ComboBox cmbLimitMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
    private readonly NumericUpDown numLimit = new() { Minimum = 0, Maximum = 1000000, Width = 90 };
    private readonly Button btnRecode = new() { Text = "Сжатие картинок (JSON на S3 и Excel)...", AutoSize = true };
    private readonly Label lblRecode = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(8, 6, 3, 0) };
    private readonly ComboBox cmbStale = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
    private readonly Label lblSlug = new() { AutoSize = true, ForeColor = SystemColors.GrayText };

    // ---- низ
    private readonly ProgressBar progress = new() { Dock = DockStyle.Fill, Minimum = 0, Maximum = 1000, Style = ProgressBarStyle.Continuous };   // 1000 делений = точность 0,1%
    private readonly Label lblPercent = new() { Dock = DockStyle.Right, Width = 84, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 11F, FontStyle.Bold) };
    private readonly Label lblStatus = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Label lblTimes = new() { Dock = DockStyle.Bottom, Height = 20, TextAlign = ContentAlignment.MiddleLeft, ForeColor = SystemColors.GrayText, Visible = false };
    private readonly System.Windows.Forms.Timer progressTimer = new() { Interval = 250 };
    private System.Diagnostics.Stopwatch? runWatch;
    private double overallPercent, smoothedTotalSec;          // общий прогресс 0–100 и сглаженная оценка полного времени
    private string statusBase = "", stageText = "", baseTitle = "";

    public NetworksForm()
    {
        Icon = AppIcon.Get();
        store = AppStorage.Load();
        cache = new SourceCache(store.Settings.CacheDir, store.Settings);

        Text = "FeedForge";
        Font = new Font("Segoe UI", 9F);
        Width = 1250;
        Height = 780;
        MinimumSize = new Size(1000, 600);
        StartPosition = FormStartPosition.CenterScreen;

        FillCombos();
        BuildLayout();
        WireEvents();

        progressTimer.Tick += OnProgressTick;
        RefreshList(null);
        lblStatus.Text = "Добавьте сеть и нажмите «Старт».";
        Shown += (_, _) =>
        {
            // ширина считается после показа окна (с учётом масштаба экрана): слева список, справа настройки
            try
            {
                split.Panel1MinSize = 360;
                split.Panel2MinSize = 480;
                split.SplitterDistance = Math.Clamp((int)(split.Width * 0.47), 360, Math.Max(360, split.Width - 480));
            }
            catch { }
            FitColumns();
            UpdateEmptyHint();
            ApplyCardWidths();
            if (store.Warning != null) MessageBox.Show(this, store.Warning, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };
    }

    // ================================================================== построение окна

    private void FillCombos()
    {
        cmbPreset.Items.AddRange(new object[]
        {
            "Как в исходных файлах (рекомендуется): у каждого каталога свои цены",
            "Общий каталог для всей России: один оффер на товар, цена максимальная",
            "Свои настройки (расширенные)"
        });
        cmbPrice.Items.AddRange(new object[] { "Минимальная", "Максимальная", "Средняя", "Медиана" });
        cmbTypePrefix.Items.AddRange(new object[] { "Авто — убирать, если это категория магазина", "Всегда добавлять", "Никогда не добавлять" });
        // для JSON: отдельных файлов по регионам и магазинам не бывает, их выбор — в окне настроек Excel
        // порядок пунктов: 0 → RegionMode.Ignore, 1 → AllRegions, 2 → RegionsMerged (см. GeoToIndex / IndexToGeo)
        cmbGeo.Items.AddRange(new object[]
        {
            "Не разбивать — один результат на все магазины",
            "Только товары, которые есть во всех регионах или магазинах",
            "По регионам — охват и цены считаются в каждом регионе отдельно"
        });
        cmbLimitMode.Items.AddRange(new object[]
        {
            "На весь результат", "На каждый каталог (магазин / регион)"
        });
        cmbStale.Items.AddRange(new object[]
        {
            "Спрашивать, конвертировать ли", "Всегда конвертировать", "Всегда пропускать"
        });
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 3, 3, 3) };
        foreach (var c in controls)
        {
            if (c is Label l && l.Margin == new Padding(3)) l.Margin = new Padding(0, 6, 6, 0);
            row.Controls.Add(c);
        }
        return row;
    }

    private static Label Lbl(string text) => new() { Text = text, AutoSize = true };

    private static Label Hdr(string text) => new()
    {
        Text = text, AutoSize = true, Font = new Font("Segoe UI Semibold", 9F), Margin = new Padding(3, 12, 3, 2)
    };

    private void BuildLayout()
    {
        // колонки списка
        list.Columns.Add("Сеть", 190);
        list.Columns.Add("Источников", 90);
        list.Columns.Add("Актуальность", 120);
        list.Columns.Add("Последний запуск", 120);
        list.Columns.Add("Списки", 100);
        list.SmallImageList = new ImageList { ImageSize = new Size(1, 26) };   // выше строки: удобнее читать и попадать мышью
        list.Controls.Add(lblEmpty);

        // Шапку (с общей галочкой слева от «Сеть») и ячейки таблицы рисуем сами: так выбранная строка получает мягкую подсветку
        list.OwnerDraw = true;
        list.DrawColumnHeader += DrawListHeader;
        list.DrawItem += (_, e) => e.DrawDefault = false;   // всё рисуется в DrawListSubItem
        list.DrawSubItem += DrawListSubItem;
        list.ColumnClick += (_, e) =>
        {
            // щелчок по галочке в шапке отмечает все сети или снимает отметки
            if (e.Column == 0 && list.PointToClient(Cursor.Position).X <= 30) SetAllChecked(allState != CheckState.Checked);
        };
        typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.SetValue(list, true);   // без мерцания при перерисовке

        // вкладка «Настройки»: карточки
        var settings = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            AutoScroll = true, Padding = new Padding(12), BackColor = Color.FromArgb(246, 246, 246)
        };
        settingsPanel = settings;
        lblSlug.Margin = new Padding(3, 0, 3, 8);
        settings.Controls.Add(lblSlug);

        rowCatalogDays = Row(Lbl("Срок действия каталогов, дней:"), numCatalogDays, Lbl("(0 — как в файле; иначе date_end = date_start + N)"));
        var cardMode = new SettingsCard("Режим сборки");
        rowTypePrefix = Row(Lbl("YML: typePrefix в названии:"), cmbTypePrefix);
        chkShowAll.CheckedChanged += (_, _) => ApplyFormatVisibility();
        chkCombine.CheckedChanged += (_, _) => UpdateCombineHint();
        cardMode.AddContent(lblFormat, chkShowAll, cmbPreset, lblPresetHint, chkCombine, lblCombineHint, rowCatalogDays, rowTypePrefix,
            Row(Lbl("Если фид старый:"), cmbStale),
            Row(Lbl("Считать фид старым через, дн.:"), numStaleNet, lblStaleNetHint));
        settings.Controls.Add(cardMode);

        // Отбор по цене и охвату: виден в режимах «Общий каталог» и «Свои настройки»
        var cardPrice = new SettingsCard("Цена и охват");
        cardPrice.AddContent(
            Row(Lbl("Макс. разброс цен, %:"), numSpread, Lbl("  Цена:"), cmbPrice),
            chkSpreadOff,
            Row(chkShop, numShop));
        cardRussia = new SettingsCard("Каталог «Россия»");
        cardRussia.AddContent(
            new Label
            {
                Text = "Каталог, который программа создаёт сама: для режима «Общий каталог» и для YML-фидов.",
                AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 8)
            },
            Row(Lbl("Срок действия, дней:"), numYmlDays),
            Row(Lbl("Условия:"), txtYmlConditions));
        selPanel.Controls.Add(cardPrice);
        selPanel.Controls.Add(cardRussia);
        settings.Controls.Add(selPanel);

        var cardLimit = new SettingsCard("Акции и лимит");
        cardLimit.AddContent(
            chkPromo,
            chkPreferPromo,
            Row(Lbl("Лимит офферов в JSON:"), numLimit, Lbl("(0 — без лимита)")),
            Row(Lbl("Применять:"), cmbLimitMode),
            chkRepeats,
            lblRepeatsHint);
        settings.Controls.Add(cardLimit);

        cardS3 = new SettingsCard("Выгрузка на S3 и картинки", collapsible: true, expanded: false);
        cardS3.AddContent(chkUpload, chkImagesS3, chkExcludeSmall, Row(btnRecode, lblRecode));
        settings.Controls.Add(cardS3);

        // Расширенные настройки: видны только в режиме «Свои настройки»
        cardGeo = new SettingsCard("Гео и товары", collapsible: true, expanded: false);
        cardGeo.AddContent(Row(Lbl("Гео в JSON:"), cmbGeo), chkSubject, chkMerge);
        advPanel.Controls.Add(cardGeo);
        settings.Controls.Add(advPanel);

        cards.AddRange(new[] { cardMode, cardPrice, cardRussia, cardLimit, cardS3, cardGeo });
        settings.Resize += (_, _) => ApplyCardWidths();
        settings.ClientSizeChanged += (_, _) => ApplyCardWidths();   // в том числе когда появилась вертикальная прокрутка
        tabSettings.BackColor = settings.BackColor;
        tabSettings.Controls.Add(settings);
        tabSettings.Tag = settings;

        var srcHint = new Label
        {
            Text = "Для YML-источника можно задать target (например, «Москва»): тогда он станет отдельным каталогом с этим target " +
                   "вместо общего каталога «Россия». Выберите источник и нажмите «Изменить источник…» (или двойной щелчок).",
            AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 6, 3, 6)
        };
        var srcBottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(6)
        };
        srcBottom.Controls.Add(btnEditSource);
        srcBottom.Controls.Add(srcHint);
        tabSources.Controls.Add(lstSources);
        tabSources.Controls.Add(srcBottom);
        tabLog.Controls.Add(log);
        tabHistory.Controls.Add(lstHistory);
        tabErrors.Controls.Add(lstErrors);
        foreach (var (title, width) in new[] { ("Сеть", 150), ("Что случилось", 340), ("Что можно сделать", 320) })
            lstErrors.Columns.Add(title, width);
        foreach (var (title, width) in new[] { ("Дата", 110), ("Режим", 80), ("Статус", 200), ("Файлов", 55), ("Офферов", 65), ("Картинки (новых / уже было / ошибок)", 210), ("Время", 60) })
            lstHistory.Columns.Add(title, width);
        tabs.TabPages.Add(tabSettings);
        tabs.TabPages.Add(tabSources);
        tabs.TabPages.Add(tabHistory);
        tabs.TabPages.Add(tabErrors);
        tabs.TabPages.Add(tabLog);

        split.Dock = DockStyle.Fill;
        split.Orientation = Orientation.Vertical;
        split.SplitterWidth = 5;
        split.TabStop = false;   // без рамки фокуса на разделителе
        var listHeader = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 1, Padding = new Padding(6, 6, 6, 4) };
        listHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        listHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        cmbList.Dock = DockStyle.Fill;
        cmbList.Margin = new Padding(4, 3, 4, 3);
        btnLists.Height = 26;
        listHeader.Controls.Add(cmbList, 0, 0);
        listHeader.Controls.Add(btnLists, 1, 0);
        split.Panel1.Controls.Add(list);
        split.Panel1.Controls.Add(listHeader);
        split.Panel2.Controls.Add(tabs);

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(6, 6, 6, 2) };
        Control Sep() => new Panel { Width = 1, Height = 20, BackColor = Color.FromArgb(205, 205, 205), Margin = new Padding(6, 4, 6, 4) };
        // группы: запуск | расчёты | сети | настройки
        foreach (var c in new Control[] { btnStart, btnStop, Sep(), btnPreview, btnAnalyze, btnOld, Sep(), btnAdd, btnS3Nets, Sep(), btnEdit, btnDelete, Sep(), btnSettings })
        {
            if (c is ToolButton) c.Margin = new Padding(1, 2, 1, 2);
            top.Controls.Add(c);
        }
        tips.SetToolTip(btnStart, "Собрать JSON и загрузить на S3 для отмеченных сетей");
        tips.SetToolTip(btnStop, "Остановить текущую обработку");
        tips.SetToolTip(btnPreview, "Посчитать результат при текущих настройках, ничего не записывая");
        tips.SetToolTip(btnAnalyze, "Прочитать фиды и подсказать настройки для сети");
        tips.SetToolTip(btnOld, "Выгрузить Excel с картинками (локально)");
        tips.SetToolTip(btnLists, "Списки сетей: создать, переименовать, удалить");

        progressRowPanel.Controls.Add(progress);   // заполняет всё, кроме процента справа
        progressRowPanel.Controls.Add(lblPercent);

        bottomPanel.Controls.Add(lblStatus);       // сеть и текущий этап
        bottomPanel.Controls.Add(lblTimes);        // прошло / осталось / во сколько закончится
        bottomPanel.Controls.Add(progressRowPanel);

        // порядок: сначала заполняющий элемент, потом нижняя и верхняя панели
        Controls.Add(split);
        Controls.Add(bottomPanel);
        Controls.Add(top);
    }

    private void WireEvents()
    {
        btnAdd.Click += (_, _) => AddNetwork();
        btnS3Nets.Click += (_, _) => AddNetworksFromS3();
        btnEditSource.Click += (_, _) => EditSource();
        lstSources.DoubleClick += (_, _) => EditSource();
        btnEdit.Click += (_, _) => EditNetwork();
        btnDelete.Click += (_, _) => DeleteNetwork();
        btnSettings.Click += (_, _) => OpenSettings();
        btnOld.Click += async (_, _) => await StartExcelAsync();
        btnPreview.Click += async (_, _) => await StartAsync(RunKind.Preview);
        btnAnalyze.Click += async (_, _) => await StartAsync(RunKind.Analyze);
        btnStart.Click += async (_, _) => await StartAsync(RunKind.Json);
        btnStop.Click += (_, _) => cts?.Cancel();
        btnRecode.Click += (_, _) => EditRecode();

        list.SelectedIndexChanged += (_, _) => ShowCurrent();
        list.ItemChecked += (_, e) =>
        {
            if (applying || e.Item.Tag is not NetworkConfig n) return;
            n.Enabled = e.Item.Checked;
            store.SaveNetwork(n);
            UpdateCheckAll();
        };
        list.DoubleClick += (_, _) => EditNetwork();
        list.ContextMenuStrip = menuNet;
        menuNet.Opening += BuildNetworkMenu;
        cmbList.SelectedIndexChanged += (_, _) => ListChanged();
        btnLists.Click += (_, _) => ShowListsMenu();
        list.Resize += (_, _) => { FitColumns(); UpdateEmptyHint(); };

        foreach (var c in new Control[] { numSpread, numShop, numLimit, numYmlDays, numCatalogDays, numStaleNet })
            ((NumericUpDown)c).ValueChanged += (_, _) => SettingChanged();
        foreach (var c in new[] { cmbPrice, cmbGeo, cmbLimitMode, cmbStale, cmbTypePrefix })
            c.SelectedIndexChanged += (_, _) => SettingChanged();
        txtYmlConditions.TextChanged += (_, _) => SettingChanged();
        cmbPreset.SelectedIndexChanged += (_, _) => PresetChanged();
        foreach (var c in new[] { chkSpreadOff, chkShop, chkSubject, chkPromo, chkMerge, chkCombine, chkUpload, chkImagesS3, chkExcludeSmall, chkRepeats, chkPreferPromo })
            c.CheckedChanged += (_, _) => SettingChanged();

        FormClosing += (_, e) =>
        {
            if (!busy) return;
            if (MessageBox.Show(this, "Идёт обработка. Остановить и выйти?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes)
                e.Cancel = true;
            else
                cts?.Cancel();
        };
    }

    // ================================================================== карточки настроек и галочка «все сети»

    private void ApplyCardWidths()
    {
        if (settingsPanel == null) return;
        int w = Math.Max(320, settingsPanel.ClientSize.Width - settingsPanel.Padding.Horizontal - 2);
        foreach (var c in cards) c.SetWidth(w);
        lblSlug.MaximumSize = new Size(w, 0);   // длинная строка с папками переносится, а не растягивает панель
    }

    /// <summary>Сводка в заголовке свёрнутых карточек: чтобы не открывать их ради одного взгляда.</summary>
    private void UpdateCardSummaries()
    {
        string upload = chkUpload.Checked ? "да" : "нет";
        string images = chkImagesS3.Checked ? "да" : "нет";
        if (cardS3 != null) cardS3.Summary = "JSON на S3: " + upload + " · сжатие картинок: " + images;

        string geo = cmbGeo.SelectedIndex == 1 ? "во всех регионах" : cmbGeo.SelectedIndex == 2 ? "по регионам" : "не разбивать";
        string unique = chkMerge.Checked ? "да" : "нет";
        if (cardGeo != null) cardGeo.Summary = "гео: " + geo + " · уникальные: " + unique;
    }

    // Подсветка выбранной строки: светло-голубой фон и обычный тёмный текст (цветные статусы на нём читаются)
    private static readonly Color SelectedRowBack = Color.FromArgb(218, 232, 247);

    /// <summary>Ячейка таблицы сетей: фон (с подсветкой выбранной строки), галочка в первой колонке и текст своим цветом.</summary>
    private void DrawListSubItem(object? sender, DrawListViewSubItemEventArgs e)
    {
        if (e.Item == null || e.SubItem == null || e.Graphics == null) return;
        var g = e.Graphics;
        var row = e.Item.GetBounds(ItemBoundsPortion.Entire);
        Rectangle cell = e.ColumnIndex == 0
            ? new Rectangle(row.Left, row.Top, list.Columns[0].Width, row.Height)
            : e.Bounds;

        using (var back = new SolidBrush(e.Item.Selected ? SelectedRowBack : list.BackColor))
            g.FillRectangle(back, cell);

        Rectangle textRect;
        if (e.ColumnIndex == 0)
        {
            // галочка стоит в области слева от значка строки, по центру
            var state = e.Item.Checked ? System.Windows.Forms.VisualStyles.CheckBoxState.CheckedNormal
                                       : System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal;
            var glyph = CheckBoxRenderer.GetGlyphSize(g, state);
            int checkArea = e.Item.GetBounds(ItemBoundsPortion.Icon).Left - cell.Left;
            if (checkArea < glyph.Width) checkArea = glyph.Width + 8;
            CheckBoxRenderer.DrawCheckBox(g, new Point(cell.Left + (checkArea - glyph.Width) / 2, cell.Top + (cell.Height - glyph.Height) / 2), state);

            var label = e.Item.GetBounds(ItemBoundsPortion.Label);
            textRect = new Rectangle(label.Left + 2, cell.Top, Math.Max(0, cell.Right - label.Left - 4), cell.Height);
        }
        else
        {
            textRect = new Rectangle(cell.Left + 6, cell.Top, Math.Max(0, cell.Width - 8), cell.Height);
        }

        TextRenderer.DrawText(g, e.SubItem.Text, e.SubItem.Font, textRect, e.SubItem.ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    /// <summary>Шапка таблицы: слева от названия колонки «Сеть» стоит общая галочка.</summary>
    private void DrawListHeader(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        e.DrawBackground();
        var b = e.Bounds;
        int x = b.Left + 6;
        if (e.ColumnIndex == 0)
        {
            var state = allState == CheckState.Checked ? System.Windows.Forms.VisualStyles.CheckBoxState.CheckedNormal
                      : allState == CheckState.Indeterminate ? System.Windows.Forms.VisualStyles.CheckBoxState.MixedNormal
                      : System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal;
            var glyph = CheckBoxRenderer.GetGlyphSize(e.Graphics, state);
            CheckBoxRenderer.DrawCheckBox(e.Graphics, new Point(b.Left + 4, b.Top + (b.Height - glyph.Height) / 2), state);
            x = b.Left + 4 + glyph.Width + 5;
        }
        var textRect = new Rectangle(x, b.Top, Math.Max(0, b.Right - x - 2), b.Height);
        TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? "", list.Font, textRect, SystemColors.ControlText,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    // ================================================================== вид таблицы сетей и нижней панели

    /// <summary>Нижняя панель: в покое тонкая строка состояния, во время работы — ещё и прогресс.</summary>
    private void ShowProgressArea(bool show)
    {
        progressRowPanel.Visible = lblTimes.Visible = show;
        bottomPanel.Height = show ? 80 : 34;
    }

    /// <summary>Колонка «Сеть» занимает всё свободное место, остальные — фиксированной ширины.</summary>
    private void FitColumns()
    {
        if (list.Columns.Count < 5) return;
        list.Columns[4].Width = ActiveList() == null ? 100 : 0;   // «Списки» нужны только в режиме «Все сети»
        int fixedWidth = list.Columns[1].Width + list.Columns[2].Width + list.Columns[3].Width + list.Columns[4].Width;
        list.Columns[0].Width = Math.Max(120, list.ClientSize.Width - fixedWidth - 6);   // запас, чтобы не появлялась горизонтальная прокрутка
    }

    /// <summary>Подсказка вместо пустой таблицы.</summary>
    private void UpdateEmptyHint()
    {
        bool empty = list.Items.Count == 0;
        lblEmpty.Visible = empty;
        if (!empty) return;
        lblEmpty.Text = store.Networks.Count == 0
            ? "Сетей пока нет.\nНажмите «Сеть», чтобы добавить первую."
            : ActiveList() is { } l
                ? $"В списке «{l.Name}» пока нет сетей.\nВ режиме «Все сети» нажмите на сеть правой кнопкой\nи выберите «Добавить в список»."
                : "Сетей пока нет.";
        lblEmpty.SetBounds(12, 46, Math.Max(100, list.ClientSize.Width - 24), 90);
    }

    /// <summary>Общая галочка над таблицей: отмечено всё, ничего или часть (промежуточное состояние).</summary>
    private void UpdateCheckAll()
    {
        int total = list.Items.Count, on = list.CheckedItems.Count;
        var state = total == 0 || on == 0 ? CheckState.Unchecked : on == total ? CheckState.Checked : CheckState.Indeterminate;
        if (state == allState) return;
        allState = state;
        list.Refresh();   // перерисовать шапку
    }

    /// <summary>Последний запуск одной колонкой: значок результата и дата, цвет по результату.</summary>
    private (string Text, Color Color) RunCell(NetworkConfig n)
    {
        string s = n.LastStatus ?? "";
        string date = FormatRun(n);
        if (s.Length == 0) return (date, SystemColors.WindowText);
        // предрасчёт и анализ ничего не собирают: показываем дату последнего настоящего запуска без значка результата
        if (s.StartsWith("Анализ") || s.StartsWith("Предрасчёт"))
            return (date.Length > 0 ? date : "нет запусков", SystemColors.GrayText);
        bool ok = s == "OK";
        bool err = s.StartsWith("Ошибка");
        string icon = ok ? "✓" : err ? "✕" : "⚠";
        Color color = ok ? Color.FromArgb(22, 128, 61) : err ? Color.FromArgb(190, 30, 45) : Color.FromArgb(180, 100, 0);
        string text = date.Length > 0 ? date : (s.Length > 20 ? s[..20] + "…" : s);
        return ($"{icon} {text}", color);
    }

    private void SetSub(ListViewItem item, int index, string text, Color color)
    {
        while (item.SubItems.Count <= index) item.SubItems.Add("");
        item.SubItems[index].Text = text;
        item.SubItems[index].ForeColor = color;
    }

    private void SetRowCells(ListViewItem item, NetworkConfig n)
    {
        item.UseItemStyleForSubItems = false;
        item.Text = n.Name;
        SetSub(item, 1, n.Sources.Count.ToString(), SystemColors.GrayText);
        string fresh = freshness.TryGetValue(n.Id, out var f) ? f : "";
        SetSub(item, 2, fresh, fresh.StartsWith("старый") ? Color.FromArgb(180, 100, 0) : fresh == "дата неизвестна" ? SystemColors.GrayText : SystemColors.WindowText);
        var (runText, runColor) = RunCell(n);
        SetSub(item, 3, runText, runColor);
        SetSub(item, 4, ListNames(n), SystemColors.GrayText);
        string s = n.LastStatus ?? "";
        string date = FormatRun(n);
        item.ToolTipText = s.Length == 0 && date.Length == 0 ? "" : $"{(s.Length > 0 ? s : "Запусков ещё не было")}{(date.Length > 0 ? $"\nПоследний запуск: {date}" : "")}";
    }

    // ================================================================== список и панель настроек

    private static string FormatRun(NetworkConfig n) =>
        n.LastRunUtc is { } t ? t.ToLocalTime().ToString("dd.MM HH:mm") : "";

    private void RefreshList(string? selectId)
    {
        RefreshListCombo();
        applying = true;
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            foreach (var n in VisibleNetworks().ToList())
            {
                var item = new ListViewItem(n.Name) { Tag = n, Checked = n.Enabled };
                SetRowCells(item, n);
                list.Items.Add(item);
                if (n.Id == selectId) item.Selected = true;
            }
        }
        finally
        {
            list.EndUpdate();
            applying = false;
        }
        if (list.SelectedItems.Count == 0 && list.Items.Count > 0 && selectId == null) list.Items[0].Selected = true;
        FitColumns();
        UpdateEmptyHint();
        UpdateCheckAll();
        ShowCurrent();
    }

    private void UpdateRow(NetworkConfig n)
    {
        foreach (ListViewItem item in list.Items)
        {
            if (!ReferenceEquals(item.Tag, n)) continue;
            SetRowCells(item, n);
        }
    }

    private void ShowCurrent()
    {
        current = list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as NetworkConfig : null;
        ((Control)tabSettings.Tag!).Enabled = current != null;
        lstSources.Items.Clear();
        lstHistory.Items.Clear();
        if (current == null)
        {
            lblSlug.Text = "";
            return;
        }

        ShowHistory();
        if (current.Build.PromoOnly && current.PreferPromo)   // взаимоисключающие: при «Только акционные» «Сначала акционные» не нужно
        {
            current.PreferPromo = false;
            store.SaveNetwork(current);
        }
        if (current.LimitMode == 2)   // режим «на каждый результирующий файл» убран: он работал так же, как «на весь результат»
        {
            current.LimitMode = 0;
            store.SaveNetwork(current);
        }
        // старые сети: разбивка на отдельные файлы по регионам/магазинам — это настройка Excel, в JSON её не бывает
        if (current.Build.GeoMode is 2 or 3)
        {
            current.Build.ExcelGeoMode ??= current.Build.GeoMode;
            current.Build.GeoMode = current.Build.GeoMode == 2 ? 4 : 0;
            store.SaveNetwork(current);
        }
        applying = true;
        try
        {
            var s = current.Build;
            cmbPreset.SelectedIndex = Math.Clamp(current.Preset, 0, 2);
            lblPresetHint.Text = PresetHint(cmbPreset.SelectedIndex);
            // «Общий каталог»: файлы сети всегда собираются в один каталог, а сроки задаёт блок «Каталог «Россия»»
        bool commonMode = cmbPreset.SelectedIndex == 1;
        chkCombine.Visible = lblCombineHint.Visible = !commonMode;
        chkRepeats.Visible = lblRepeatsHint.Visible = !commonMode;   // в «Общем каталоге» каталог один — повторов нет
        if (formatShownFor != current.Id) { formatShownFor = current.Id; chkShowAll.Checked = false; }   // «Показать все» — только на время просмотра одной сети
        ApplyFormatVisibility();
        selPanel.Visible = cmbPreset.SelectedIndex >= 1;    // цена и охват — в режимах «Общий каталог» и «Свои настройки»
            advPanel.Visible = cmbPreset.SelectedIndex == 2;   // остальные расширенные настройки — только в «Свои настройки»
            chkPreferPromo.Checked = current.PreferPromo;
            numSpread.Value = Math.Clamp(s.Spread, numSpread.Minimum, numSpread.Maximum);
            chkSpreadOff.Checked = s.SpreadOff;
            numSpread.Enabled = !s.SpreadOff;
            numYmlDays.Value = Math.Clamp(current.YmlDays, 1, 60);
            numStaleNet.Value = Math.Clamp(current.StaleDays, 0, 365);
            lblStaleNetHint.Text = $"(0 — как в общих настройках: {store.Settings.StaleDays} дн.)";
            numCatalogDays.Value = Math.Clamp(current.CatalogDays, 0, 60);
            txtYmlConditions.Text = current.YmlConditions;
            cmbTypePrefix.SelectedIndex = Math.Clamp(current.TypePrefixMode, 0, cmbTypePrefix.Items.Count - 1);
            cmbPrice.SelectedIndex = Math.Clamp(s.PriceMode, 0, cmbPrice.Items.Count - 1);
            chkShop.Checked = s.ShopFilter;
            numShop.Value = Math.Clamp(s.ShopPercent, numShop.Minimum, numShop.Maximum);
            cmbGeo.SelectedIndex = GeoToIndex(s.GeoMode);
            chkSubject.Checked = s.RegionBySubject;
            chkPromo.Checked = s.PromoOnly;
            chkMerge.Checked = s.Merge;
            chkCombine.Checked = s.Combine;
            UpdateCombineHint();
            numLimit.Value = Math.Clamp(s.Limit, 0, (int)numLimit.Maximum);
            cmbLimitMode.SelectedIndex = Math.Clamp(current.LimitMode, 0, cmbLimitMode.Items.Count - 1);
            chkUpload.Checked = current.UploadToS3;
            chkRepeats.Checked = current.AllowRepeats;
            chkImagesS3.Checked = current.ImagesToS3;
            chkExcludeSmall.Checked = current.ExcludeSmallImages;
            recode = BuildRecode(s);
            lblRecode.Text = recode.Describe();
            cmbStale.SelectedIndex = Math.Clamp((int)current.StaleAction, 0, cmbStale.Items.Count - 1);
        }
        finally
        {
            applying = false;
        }

        numShop.Enabled = chkShop.Checked;
        chkPreferPromo.Enabled = !chkPromo.Checked;   // при «Только акционные» неакционных нет — «Сначала акционные» не нужно
        chkPromo.Enabled = !chkPreferPromo.Checked;   // и наоборот: «Сначала акционные» берёт и обычные товары, «Только акционные» их исключает
        UpdateCardSummaries();
        lblSlug.Text = $"Папка: {current.Slug}    (Excel: {Path.Combine(store.Settings.OutputDir, current.Slug)};  JSON: {Path.Combine(store.Settings.OutputDir, current.Slug, "json")})";
        foreach (var src in current.Sources)
            lstSources.Items.Add(src.Source + (src.Label != null ? "   [" + src.Label + "]" : "") +
                                 (!string.IsNullOrWhiteSpace(src.Region) ? "   → target: " + src.Region : ""));
    }

    /// <summary>Значения отбора для готовых режимов. 0 — без фильтров по цене и магазинам (максимум товаров), 1 — одна цена на товар.</summary>
    private static void ApplyPresetValues(UiSettings s, int preset)
    {
        if (preset == 0)
        {
            s.SpreadOff = true;
            s.ShopFilter = false;
            s.GeoMode = 0;
            s.RegionBySubject = false;
            s.Merge = true;
        }
        else if (preset == 1)
        {
            s.SpreadOff = false;
            s.Spread = 5;
            s.PriceMode = 1;
            s.ShopFilter = true;
            s.ShopPercent = 100;
            s.GeoMode = 0;
            s.RegionBySubject = false;
            s.Merge = true;
        }
    }

    // Какие настройки показывать, зависит от формата источников сети (он запоминается при анализе и запуске):
    // для JSON скрываются настройки YML, для YML — срок действия каталогов. Пока формат неизвестен или источники смешанные — всё.
    // Пояснение под галочкой «Объединить файлы»: от неё зависит, как считаются итог, предрасчёт и анализ
    private void UpdateCombineHint() =>
        lblCombineHint.Text = chkCombine.Checked
            ? "Итог, предрасчёт и анализ считаются по всем файлам сети вместе: один общий результат, повторяющиеся магазины и товары учитываются один раз."
            : "Каждый файл сети обрабатывается отдельно: свой результат, свой предрасчёт и свой отчёт анализа, общего итога по сети нет.";

    private void ApplyFormatVisibility()
    {
        int kind = current?.SourceKind ?? 0;
        bool known = kind is 1 or 2;
        bool all = !known || chkShowAll.Checked;
        bool commonMode = cmbPreset.SelectedIndex == 1;

        lblFormat.Visible = chkShowAll.Visible = known;
        if (known)
        {
            string other = kind == 1 ? "YML" : "JSON";
            lblFormat.Text = $"Источники сети: {(kind == 1 ? "JSON" : "YML")}. " +
                (chkShowAll.Checked ? $"Показаны все настройки, в том числе нужные только для {other}." : $"Настройки для {other} скрыты.");
        }

        if (rowTypePrefix != null) rowTypePrefix.Visible = all || kind == 2;
        if (rowCatalogDays != null) rowCatalogDays.Visible = !commonMode && (all || kind != 2);
        if (cardRussia != null) cardRussia.Visible = all || kind == 2 || commonMode;
    }

    private void PresetChanged()
    {
        if (applying || current == null) return;
        int idx = Math.Max(0, cmbPreset.SelectedIndex);
        current.Preset = idx;
        if (idx < 2) ApplyPresetValues(current.Build, idx);
        store.SaveNetwork(current);
        ShowCurrent();   // перечитать значения в элементах
    }

    private static string PresetHint(int preset) => preset switch
    {
        0 => "Каталоги, регионы и цены остаются как в файлах. Фильтры по цене и магазинам не применяются, поэтому товаров получается максимум.",
        1 => "Все файлы сети собираются в один каталог с гео «Россия»: товары по названию, цена — максимальная, товары с разбросом цен больше заданного отбрасываются. Лимит — число офферов в этом каталоге.",
        _ => "Все параметры отбора настраиваются вручную: ниже появятся расширенные настройки."
    };

    private void SettingChanged()
    {
        if (applying || current == null) return;
        numShop.Enabled = chkShop.Checked;
        chkPreferPromo.Enabled = !chkPromo.Checked;
        chkPromo.Enabled = !chkPreferPromo.Checked;
        var s = current.Build;
        s.Spread = numSpread.Value;
        s.SpreadOff = chkSpreadOff.Checked;
        numSpread.Enabled = !s.SpreadOff;
        current.YmlDays = (int)numYmlDays.Value;
        current.StaleDays = (int)numStaleNet.Value;
        current.CatalogDays = (int)numCatalogDays.Value;
        current.YmlConditions = txtYmlConditions.Text.Trim();
        current.TypePrefixMode = Math.Max(0, cmbTypePrefix.SelectedIndex);
        s.PriceMode = Math.Max(0, cmbPrice.SelectedIndex);
        s.ShopFilter = chkShop.Checked;
        s.ShopPercent = numShop.Value;
        s.GeoMode = IndexToGeo(cmbGeo.SelectedIndex);
        s.RegionBySubject = chkSubject.Checked;
        s.PromoOnly = chkPromo.Checked;
        s.Merge = chkMerge.Checked;
        s.Combine = chkCombine.Checked;
        s.Limit = (int)numLimit.Value;
        current.LimitMode = Math.Max(0, cmbLimitMode.SelectedIndex);
        current.UploadToS3 = chkUpload.Checked;
        current.AllowRepeats = chkRepeats.Checked;
        current.PreferPromo = chkPreferPromo.Checked;
        current.ImagesToS3 = chkImagesS3.Checked;
        current.ExcludeSmallImages = chkExcludeSmall.Checked;
        current.StaleAction = (StaleAction)Math.Max(0, cmbStale.SelectedIndex);
        store.SaveNetwork(current);
        UpdateCardSummaries();
    }

    private void EditRecode()
    {
        if (current == null) return;
        using var dlg = new RecoderForm(recode);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        recode = dlg.Result;
        lblRecode.Text = recode.Describe();
        var s = current.Build;
        s.RecodeEnabled = recode.Enabled;
        s.RecodeFormat = (int)recode.Format;
        s.RecodeMaxSide = recode.MaxSide;
        s.RecodeQuality = recode.Quality;
        s.RecodeMaxKb = recode.MaxBytes / 1000;
        store.SaveNetwork(current);
    }

    // ================================================================== сети и настройки

    private void AddNetwork()
    {
        using var dlg = new NetworkDialog(null, w => store.UniqueSlug(w, null), store.Settings);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var n = new NetworkConfig { Name = dlg.NetworkName, Slug = dlg.Slug, Sources = dlg.Sources };
        n.SetAuth(dlg.UseAuth, dlg.AuthLogin, dlg.NewPassword);
        // новая сеть начинает с настроек, выбранных в старом окне
        n.Build = new UiSettings();
        n.Preset = 0;
        n.UploadToS3 = store.Settings.S3Output is { IsConfigured: true };   // загрузка JSON на S3 включена по умолчанию (если подключение настроено)
        ApplyPresetValues(n.Build, 0);
        if (ActiveList() is { } al) n.ListIds.Add(al.Id);   // новая сеть попадает в открытый список
        store.AddNetwork(n);
        RefreshList(n.Id);
    }

    private void AddNetworksFromS3()
    {
        if (!store.Settings.ConfiguredInputs.Any())
        {
            MessageBox.Show(this, "Сначала добавьте подключение к S3: «Настройки...» → вкладка «S3: входящий 1».", Text);
            return;
        }
        using var dlg = new S3BrowserDialog(store.Settings, S3BrowseMode.Networks);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var known = new HashSet<string>(
            store.Networks.SelectMany(n => n.Sources).Select(x => x.Source), StringComparer.OrdinalIgnoreCase);
        int added = 0, skipped = 0;
        string? lastId = null;
        foreach (var uri in dlg.Result)
        {
            string folder = uri.TrimEnd('/');
            string uriFolder = folder + "/";
            if (known.Contains(uriFolder)) { skipped++; continue; }

            string name = folder[(folder.LastIndexOf('/') + 1)..];
            if (name.Length == 0) name = "network";
            var n = new NetworkConfig
            {
                Name = name,
                Slug = store.UniqueSlug(name, null),
                Sources = new List<NetworkSource> { new() { Source = uriFolder } },
                Build = new UiSettings(),
                Preset = 0,
                UploadToS3 = store.Settings.S3Output is { IsConfigured: true }   // загрузка JSON на S3 включена по умолчанию (если подключение настроено)
            };
            ApplyPresetValues(n.Build, 0);
            if (ActiveList() is { } al) n.ListIds.Add(al.Id);   // и сети из S3 — тоже
            store.AddNetwork(n);
            known.Add(uriFolder);
            lastId = n.Id;
            added++;
        }
        RefreshList(lastId);
        lblStatus.Text = $"Создано сетей: {added}" + (skipped > 0 ? $", уже были: {skipped}" : "") + ".";
    }

    private void EditSource()
    {
        if (current == null || busy) return;
        int idx = lstSources.SelectedIndex;
        if (idx < 0 || idx >= current.Sources.Count)
        {
            MessageBox.Show(this, "Выберите источник в списке.", Text);
            return;
        }
        var src = current.Sources[idx];
        using var dlg = new SourceEditDialog(src);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        src.Label = dlg.LabelText;
        src.Region = dlg.Target;
        store.SaveNetwork(current);
        ShowCurrent();
        lstSources.SelectedIndex = Math.Min(idx, lstSources.Items.Count - 1);
    }

    private void EditNetwork()
    {
        if (current == null) return;
        var n = current;
        using var dlg = new NetworkDialog(n, w => store.UniqueSlug(w, n), store.Settings);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        n.Name = dlg.NetworkName;
        n.Slug = dlg.Slug;
        if (!n.Sources.Select(x => x.Source).SequenceEqual(dlg.Sources.Select(x => x.Source)))
            n.SourceKind = 0;   // источники изменились — формат определится заново при следующем анализе или запуске
        n.Sources = dlg.Sources;
        n.SetAuth(dlg.UseAuth, dlg.AuthLogin, dlg.NewPassword);
        store.SaveNetwork(n);
        RefreshList(n.Id);
    }

    private void DeleteNetwork()
    {
        if (current == null) return;
        var n = current;
        var al = ActiveList();
        bool inActive = al != null && n.ListIds.Contains(al.Id);
        using (var dlg = new DeleteNetworkDialog(n.Name, inActive ? al!.Name : null, ListNames(n)))
        {
            dlg.ShowDialog(this);
            if (dlg.Choice == DeleteChoice.Cancel) return;
            if (dlg.Choice == DeleteChoice.RemoveFromList)
            {
                n.ListIds.Remove(al!.Id);
                store.SaveNetwork(n);
                RefreshList(null);
                lblStatus.Text = $"Сеть «{n.Name}» убрана из списка «{al.Name}».";
                return;
            }
        }

        store.DeleteNetwork(n);
        long size = cache.SizeBytes(n.Slug);
        if (size > 0 && MessageBox.Show(this, $"Удалить и кэш этой сети ({size / 1024.0 / 1024.0:F0} МБ)?", Text,
                MessageBoxButtons.YesNo) == DialogResult.Yes)
            cache.Clear(n.Slug);
        RefreshList(null);
    }

    private void OpenSettings()
    {
        if (busy) return;
        using var dlg = new AppSettingsDialog(store.Settings);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        string oldData = store.Settings.DataDir;
        var s = dlg.Result;
        bool dataChanged = !string.Equals(oldData, s.DataDir, StringComparison.OrdinalIgnoreCase);
        store.Settings.DataDir = s.DataDir;
        store.Settings.CacheDir = s.CacheDir;
        store.Settings.OutputDir = s.OutputDir;
        store.Settings.KeepSources = s.KeepSources;
        store.Settings.KeepLocalJson = s.KeepLocalJson;
        store.Settings.TimezoneHours = s.TimezoneHours;
        store.Settings.StaleDays = s.StaleDays;
        store.Settings.Threads = s.Threads;
        store.Settings.Economy = s.Economy;
        store.Settings.S3Inputs = s.S3Inputs;
        store.Settings.S3Output = s.S3Output;
        store.SaveSettings();
        cache = new SourceCache(store.Settings.CacheDir, store.Settings);

        if (dataChanged)
        {
            store.ReloadNetworks();
            freshness.Clear();
            RefreshList(null);
        }
        else
        {
            ShowCurrent();
        }
    }

    // ================================================================== актуальность фида

    private sealed record SourceAge(NetworkSource Source, SourceProbe Probe, int? Age);

    /// <summary>Раскрывает S3-папки в файлы и проверяет дату каждого источника, не скачивая его.</summary>
    private async Task<List<SourceAge>> ProbeNetworkAsync(NetworkConfig n, CancellationToken ct)
    {
        var expanded = await cache.ExpandAsync(n.Sources, ct);
        var probes = await Task.WhenAll(expanded.Select(e => e.Known != null ? Task.FromResult(e.Known) : cache.ProbeAsync(e.Source.Source, ct, n.GetAuth())));
        return expanded.Select((e, i) =>
            new SourceAge(e.Source, probes[i], probes[i].Ok ? Freshness.AgeDays(probes[i].LastModified ?? probes[i].ContentDate, store.Settings) : null)).ToList();
    }

    private string DescribeFreshness(NetworkConfig net, List<SourceAge> ages)
    {
        int staleDays = Freshness.EffectiveDays(net, store.Settings);
        if (ages.Count == 0) return "";
        var known = ages.Where(a => a.Age != null).ToList();
        if (known.Count == 0) return ages.All(a => !a.Probe.Ok) ? "ошибка проверки" : "дата неизвестна";
        int stale = known.Count(a => Freshness.IsStale(a.Age, staleDays));
        if (stale == 0) return known.Max(a => a.Age) == 0 ? "обновлён сегодня" : "актуален";
        if (known.Count == 1 || stale == known.Count) return Freshness.Describe(known.Min(a => a.Age));
        return $"старых: {stale} из {known.Count}";
    }

    /// <summary>Настройки сжатия картинок из настроек сети (одно место для запуска, справки и окна Excel).</summary>
    private static RecodeOptions BuildRecode(UiSettings s) =>
        new(s.RecodeEnabled, (RecodeFormat)Math.Clamp(s.RecodeFormat, 0, 2),
            Math.Clamp(s.RecodeMaxSide, 0, 10000), Math.Clamp(s.RecodeQuality, 1, 100),
            Math.Clamp(s.RecodeMaxKb, 0, 100000) * 1000);

    // Индексы списка «Гео в JSON» ↔ RegionMode (отдельные файлы по регионам и магазинам для JSON не бывают)
    private static int GeoToIndex(int geo) => geo switch { 1 => 1, 4 => 2, 2 => 2, _ => 0 };
    private static int IndexToGeo(int idx) => idx switch { 1 => 1, 2 => 4, _ => 0 };

    /// <summary>Кнопка «JSON → Excel»: сначала окно настроек, которые есть только у Excel, потом запуск.</summary>
    private async Task StartExcelAsync(IReadOnlyList<NetworkConfig>? only = null)
    {
        if (busy) return;
        var nets = only?.ToList() ?? CheckedNetworks();
        if (nets.Count == 0)
        {
            MessageBox.Show(this, "Отметьте галочкой хотя бы одну сеть.", Text);
            return;
        }
        string title = nets.Count == 1 ? $"Настройки Excel — {nets[0].Name}" : $"Настройки Excel — отмеченных сетей: {nets.Count}";
        using var dlg = new ExcelSettingsForm(title, nets[0].Build, ExcelSharedSummary(nets[0]), nets.Count);
        var res = dlg.ShowDialog(this);
        if (res == DialogResult.Cancel) return;
        foreach (var n in nets)
        {
            n.Build.ExcelGeoMode = dlg.GeoMode;
            n.Build.ExcelLimit = dlg.Limit;
            n.Build.PartMb = dlg.PartMb;
            n.Build.Zip = dlg.Zip;
            store.SaveNetwork(n);
        }
        if (res == DialogResult.OK) await StartAsync(RunKind.Excel, nets);
    }

    /// <summary>Настройки основного окна, которые Excel тоже использует (показываются в окне настроек Excel для справки).</summary>
    private static string ExcelSharedSummary(NetworkConfig n)
    {
        var s = n.Build;
        string[] prices = { "минимальная", "максимальная", "средняя", "медиана" };
        var recode = BuildRecode(s);
        var parts = new List<string>
        {
            "цена товара: " + prices[Math.Clamp(s.PriceMode, 0, 3)],
            s.SpreadOff ? "разброс цен: не проверяется" : $"разброс цен: не больше {s.Spread}%",
            s.ShopFilter ? $"охват магазинов: не менее {s.ShopPercent}%" : "охват магазинов: не проверяется",
            "только акционные: " + (s.PromoOnly ? "да" : "нет"),
            "собирать только уникальные товары: " + (s.Merge ? "да" : "нет"),
            "объединять файлы сети в один результат: " + (s.Combine ? "да" : "нет"),
            "регион — субъект РФ: " + (s.RegionBySubject ? "да" : "нет"),
            "сжатие картинок: " + recode.Describe()
        };
        return string.Join("\n", parts.Select(p => "• " + p));
    }

    // ================================================================== списки сетей и меню по правой кнопке

    private sealed record ListChoice(NetworkList? List, string Text)
    {
        public override string ToString() => Text;
    }

    private bool fillingCombo;

    private NetworkList? ActiveList() => store.Lists.FirstOrDefault(l => l.Id == store.Settings.ActiveListId);

    /// <summary>Сети, которые показывает таблица: все или только из выбранного списка.</summary>
    private IEnumerable<NetworkConfig> VisibleNetworks()
    {
        var l = ActiveList();
        return l == null ? store.Networks : store.Networks.Where(n => n.ListIds.Contains(l.Id));
    }

    private string ListNames(NetworkConfig n) =>
        string.Join(", ", store.Lists.Where(l => n.ListIds.Contains(l.Id)).Select(l => l.Name));

    private static string NetsText(int count)
    {
        int m100 = count % 100, m10 = count % 10;
        string word = m100 is >= 11 and <= 14 ? "сетей" : m10 == 1 ? "сеть" : m10 is >= 2 and <= 4 ? "сети" : "сетей";
        return $"{count} {word}";
    }

    private void RefreshListCombo()
    {
        fillingCombo = true;
        try
        {
            var active = ActiveList();
            if (active == null) store.Settings.ActiveListId = "";   // выбранного списка уже нет
            cmbList.Items.Clear();
            cmbList.Items.Add(new ListChoice(null, $"Все сети ({store.Networks.Count})"));
            foreach (var l in store.Lists)
                cmbList.Items.Add(new ListChoice(l, $"{l.Name} ({store.Networks.Count(n => n.ListIds.Contains(l.Id))})"));
            cmbList.SelectedIndex = active == null ? 0 : store.Lists.IndexOf(active) + 1;
        }
        finally
        {
            fillingCombo = false;
        }
    }

    private void ListChanged()
    {
        if (fillingCombo || applying) return;
        store.Settings.ActiveListId = (cmbList.SelectedItem as ListChoice)?.List?.Id ?? "";
        store.SaveSettings();
        RefreshList(null);
    }

    private void SetAllChecked(bool on)
    {
        list.BeginUpdate();
        try
        {
            foreach (ListViewItem item in list.Items) item.Checked = on;
        }
        finally
        {
            list.EndUpdate();
        }
    }

    /// <summary>Над какими сетями работает пункт меню: если нажали на отмеченную сеть и отмечено несколько — над всеми отмеченными.</summary>
    private List<NetworkConfig> ContextTargets(NetworkConfig clicked)
    {
        var checkedNets = CheckedNetworks();
        return checkedNets.Count >= 2 && checkedNets.Contains(clicked) ? checkedNets : new List<NetworkConfig> { clicked };
    }

    /// <summary>Публичная ссылка на итоговый JSON сети на S3 (тот же адрес, куда файл загружается при запуске).</summary>
    private string? ResultLink(NetworkConfig n)
    {
        var c = store.Settings.S3Output;
        if (c == null || !c.IsConfigured) return null;
        string root = c.RootFolder.Trim().Trim('/');
        string key = (root.Length > 0 ? root + "/" + n.Slug : n.Slug) + "/" + n.Slug + ".json";
        string host;
        if (!string.IsNullOrWhiteSpace(c.PublicBaseUrl)) host = c.PublicBaseUrl.Trim().TrimEnd('/');
        else
        {
            host = c.Endpoint.Trim().TrimEnd('/');
            if (!host.Contains("://")) host = "https://" + host;
            host += "/" + c.Bucket;
        }
        return host + "/" + SigV4.EncodePath(key);
    }

    private void CopyResultLinks(List<NetworkConfig> nets)
    {
        var withLink = nets.Where(n => n.UploadToS3).ToList();
        if (withLink.Count == 0)
        {
            lblStatus.Text = nets.Count == 1
                ? $"У сети «{nets[0].Name}» выключена загрузка JSON на S3 — ссылки на итоговый файл нет."
                : "У выбранных сетей выключена загрузка JSON на S3 — ссылок на итоговый файл нет.";
            return;
        }
        string text = withLink.Count == 1
            ? ResultLink(withLink[0]) ?? ""
            : string.Join(Environment.NewLine, withLink.Select(n => $"{n.Name}: {ResultLink(n)}"));
        try
        {
            Clipboard.SetText(text);
            string skipped = withLink.Count < nets.Count ? $" (без загрузки на S3: {nets.Count - withLink.Count})" : "";
            lblStatus.Text = withLink.Count == 1
                ? $"Ссылка на итоговый файл сети «{withLink[0].Name}» скопирована."
                : $"Скопированы ссылки на итоговые файлы: {withLink.Count}{skipped}.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            lblStatus.Text = "Не удалось скопировать: буфер обмена занят другой программой. Попробуйте ещё раз.";
        }
    }

    private void BuildNetworkMenu(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        menuNet.Items.Clear();
        var hit = list.HitTest(list.PointToClient(Cursor.Position)).Item;

        if (hit?.Tag is not NetworkConfig clicked)
        {
            // пустое место таблицы
            menuNet.Items.Add("Отметить все", null, (_, _) => SetAllChecked(true));
            menuNet.Items.Add("Снять все отметки", null, (_, _) => SetAllChecked(false));
            menuNet.Items.Add(new ToolStripSeparator());
            menuNet.Items.Add("Новый список…", null, (_, _) => CreateList(null, true));
            return;
        }

        if (!hit.Selected) hit.Selected = true;   // клик правой кнопкой выбирает сеть, как в проводнике
        var targets = ContextTargets(clicked);
        string sfx = targets.Count > 1 ? $" — {NetsText(targets.Count)}" : "";

        menuNet.Items.Add("Старт" + sfx, null, async (_, _) => await StartAsync(RunKind.Json, targets));
        menuNet.Items.Add("Предрасчёт" + sfx, null, async (_, _) => await StartAsync(RunKind.Preview, targets));
        menuNet.Items.Add("Анализ сети" + sfx, null, async (_, _) => await StartAsync(RunKind.Analyze, targets));
        menuNet.Items.Add("JSON → Excel…" + sfx, null, async (_, _) => await StartExcelAsync(targets));
        menuNet.Items.Add(new ToolStripSeparator());

        var add = new ToolStripMenuItem("Добавить в список" + sfx);
        foreach (var l in store.Lists)
        {
            var target = l;
            bool all = targets.All(n => n.ListIds.Contains(target.Id));
            var item = new ToolStripMenuItem(target.Name) { Enabled = !all, ToolTipText = all ? "Уже в этом списке" : "" };
            item.Click += (_, _) => AddToList(targets, target);
            add.DropDownItems.Add(item);
        }
        if (store.Lists.Count > 0) add.DropDownItems.Add(new ToolStripSeparator());
        add.DropDownItems.Add("＋ Новый список…", null, (_, _) => CreateList(targets, false));
        menuNet.Items.Add(add);

        var remove = new ToolStripMenuItem("Убрать из списка" + sfx);
        foreach (var l in store.Lists.Where(x => targets.Any(n => n.ListIds.Contains(x.Id))))
        {
            var target = l;
            remove.DropDownItems.Add(target.Name, null, (_, _) => RemoveFromList(targets, target));
        }
        remove.Enabled = remove.DropDownItems.Count > 0;
        menuNet.Items.Add(remove);
        menuNet.Items.Add(new ToolStripSeparator());

        menuNet.Items.Add("Открыть папку результата", null, (_, _) => OpenFolder(Path.Combine(store.Settings.OutputDir, clicked.Slug)));
        menuNet.Items.Add("Открыть папку кэша", null, (_, _) => OpenFolder(Path.Combine(store.Settings.CacheDir, clicked.Slug)));
        var linkItem = new ToolStripMenuItem("Скопировать ссылку на итоговый файл" + sfx);
        bool s3Ready = store.Settings.S3Output is { IsConfigured: true };
        linkItem.Enabled = s3Ready;
        if (!s3Ready) linkItem.ToolTipText = "Не настроено исходящее подключение S3 (Настройки → «S3: исходящий»)";
        linkItem.Click += (_, _) => CopyResultLinks(targets);
        menuNet.Items.Add(linkItem);
        menuNet.Items.Add(new ToolStripSeparator());
        menuNet.Items.Add("Изменить…", null, (_, _) => EditNetwork());
        menuNet.Items.Add("Удалить…", null, (_, _) => DeleteNetwork());
    }

    private void OpenFolder(string path)
    {
        if (!Directory.Exists(path))
        {
            MessageBox.Show(this, $"Папки ещё нет:\n{path}\n\nОна появится после первого запуска.", Text);
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
    }

    private void AddToList(List<NetworkConfig> targets, NetworkList l)
    {
        int added = 0;
        foreach (var n in targets)
        {
            if (n.ListIds.Contains(l.Id)) continue;
            n.ListIds.Add(l.Id);
            store.SaveNetwork(n);
            added++;
        }
        RefreshList(current?.Id);
        lblStatus.Text = $"В список «{l.Name}» добавлено: {NetsText(added)}.";
    }

    private void RemoveFromList(List<NetworkConfig> targets, NetworkList l)
    {
        int removed = 0;
        foreach (var n in targets)
        {
            if (!n.ListIds.Remove(l.Id)) continue;
            store.SaveNetwork(n);
            removed++;
        }
        RefreshList(ActiveList()?.Id == l.Id ? null : current?.Id);
        lblStatus.Text = $"Из списка «{l.Name}» убрано: {NetsText(removed)}.";
    }

    /// <summary>Создаёт список; targets — сети, которые сразу в него попадут. switchTo — открыть новый список.</summary>
    private void CreateList(List<NetworkConfig>? targets, bool switchTo)
    {
        using var dlg = new TextPromptDialog("Новый список", "Название списка:", "",
            name => store.ListNameTaken(name, null) ? "Список с таким названием уже есть." : null);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var l = store.AddList(dlg.Value);
        if (targets != null)
        {
            foreach (var n in targets)
            {
                if (!n.ListIds.Contains(l.Id)) n.ListIds.Add(l.Id);
                store.SaveNetwork(n);
            }
        }
        if (switchTo)
        {
            store.Settings.ActiveListId = l.Id;
            store.SaveSettings();
        }
        RefreshList(switchTo ? null : current?.Id);
        lblStatus.Text = targets != null ? $"Список «{l.Name}» создан, сетей в нём: {targets.Count}." : $"Список «{l.Name}» создан.";
    }

    private void ShowListsMenu()
    {
        var l = ActiveList();
        menuListsBtn.Items.Clear();
        menuListsBtn.Items.Add("Новый список…", null, (_, _) => CreateList(null, true));
        var rename = menuListsBtn.Items.Add(l == null ? "Переименовать список…" : $"Переименовать «{l.Name}»…", null, (_, _) => RenameActiveList());
        var delete = menuListsBtn.Items.Add(l == null ? "Удалить список…" : $"Удалить список «{l.Name}»…", null, (_, _) => DeleteActiveList());
        rename.Enabled = delete.Enabled = l != null;
        menuListsBtn.Show(btnLists, new Point(0, btnLists.Height));
    }

    private void RenameActiveList()
    {
        var l = ActiveList();
        if (l == null) return;
        using var dlg = new TextPromptDialog("Переименовать список", "Новое название:", l.Name,
            name => store.ListNameTaken(name, l) ? "Список с таким названием уже есть." : null);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        store.RenameList(l, dlg.Value);
        RefreshList(current?.Id);
    }

    private void DeleteActiveList()
    {
        var l = ActiveList();
        if (l == null) return;
        if (MessageBox.Show(this,
                $"Удалить список «{l.Name}»?\n\nСети останутся в программе и во всех остальных списках: удаляется только сам список.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        store.DeleteList(l);
        RefreshList(null);
    }

    private List<NetworkConfig> CheckedNetworks() =>
        list.CheckedItems.Cast<ListViewItem>().Select(i => (NetworkConfig)i.Tag!).ToList();

    // ================================================================== запуск

    private void SetBusy(bool on)
    {
        busy = on;
        btnStart.Enabled = btnPreview.Enabled = btnAnalyze.Enabled = btnOld.Enabled = btnS3Nets.Enabled = btnAdd.Enabled = btnEdit.Enabled =
            btnDelete.Enabled = btnSettings.Enabled = !on;
        btnStop.Enabled = on;
        list.Enabled = cmbList.Enabled = btnLists.Enabled = !on;
        ((Control)tabSettings.Tag!).Enabled = !on && current != null;
    }

    private static string SafeName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim().TrimEnd('.');
        if (name.Length > 80) name = name[..80].TrimEnd();
        return string.IsNullOrWhiteSpace(name) ? "result" : name;
    }

    private static string SourceTitle(string source)
    {
        source = source.Trim();
        string name = "result";
        if (Converter.IsUrl(source))
        {
            try
            {
                var u = new Uri(source);
                var seg = u.Segments.Select(s => s.Trim('/')).LastOrDefault(s => s.Length > 0);
                name = !string.IsNullOrEmpty(seg) ? Path.GetFileNameWithoutExtension(seg) : u.Host;
            }
            catch { }
        }
        else
        {
            name = Path.GetFileNameWithoutExtension(source);
        }
        return SafeName(name);
    }

    private int errorCount;

    private void AddError(string network, string what, string todo)
    {
        var item = new ListViewItem(network);
        item.SubItems.Add(what);
        item.SubItems.Add(todo);
        lstErrors.Items.Add(item);
        errorCount++;
        tabErrors.Text = $"Ошибки ({errorCount})";
    }

    private void ClearErrors()
    {
        lstErrors.Items.Clear();
        errorCount = 0;
        tabErrors.Text = "Ошибки";
    }

    // Понятное объяснение ошибки и что с ней делать
    private static (string What, string Todo) Explain(Exception ex)
    {
        string m = ex.Message.Split('\n')[0];
        return ex switch
        {
            S3Exception => (m, "Проверьте подключение: Настройки → вкладки S3, а также права ключа и имя бакета."),
            HttpRequestException => ("Источник недоступен или не отвечает: " + m, "Проверьте ссылку в источниках сети и доступ в интернет, затем запустите ещё раз."),
            FileNotFoundException => (m, "Проверьте путь к файлу в источниках сети."),
            TaskCanceledException or TimeoutException => ("Источник не ответил вовремя.", "Повторите запуск позже."),
            InvalidOperationException when m.Contains("не осталось офферов") =>
                ("Пустой результат: " + m, "Нажмите «Предрасчёт» и смягчите настройки: лимит, разброс цен, охват магазинов."),
            InvalidOperationException when m.Contains("Не настроено исходящее") =>
                (m, "Откройте Настройки → вкладка «S3: исходящий» и заполните ключи."),
            InvalidOperationException when m.Contains("включите сжатие") =>
                (m, "Включите сжатие картинок («Сжатие картинок…») или выключите картинки на S3."),
            _ => (m, "Если ошибка повторяется, откройте вкладку «Журнал» — там подробности.")
        };
    }

    private void RecordRun(NetworkConfig net, RunKind kind, DateTime startedUtc, string status,
                           System.Diagnostics.Stopwatch sw, JsonRunStats s)
    {
        store.AddHistory(net, new RunRecord
        {
            StartedUtc = startedUtc,
            Kind = kind switch { RunKind.Json => "JSON", RunKind.Excel => "Excel", RunKind.Analyze => "Анализ", _ => "Предрасчёт" },
            Status = status,
            Seconds = sw.Elapsed.TotalSeconds,
            Files = s.Files, Offers = s.Offers, Catalogs = s.Catalogs, Bytes = s.Bytes,
            ImagesNew = s.ImagesNew, ImagesReused = s.ImagesReused, ImagesFailed = s.ImagesFailed,
            ExcludedSmall = s.ExcludedSmall, Uploaded = s.Uploaded
        });
        if (ReferenceEquals(net, current)) ShowHistory();
    }

    private static string FormatDuration(double sec) =>
        sec >= 60 ? $"{(int)(sec / 60)} мин {(int)(sec % 60)} с" : $"{sec:F0} с";

    private void ShowHistory()
    {
        lstHistory.Items.Clear();
        if (current == null) return;
        foreach (var r in store.LoadHistory(current))
        {
            string status = r.Status + (r.Uploaded ? " (загружено на S3)" : "");
            var item = new ListViewItem(r.StartedUtc.ToLocalTime().ToString("dd.MM.yy HH:mm"));
            item.SubItems.Add(r.Kind);
            item.SubItems.Add(status);
            item.SubItems.Add(r.Files > 0 ? r.Files.ToString() : "");
            item.SubItems.Add(r.Offers > 0 ? r.Offers.ToString() : "");
            bool hasImages = r.ImagesNew + r.ImagesReused + r.ImagesFailed > 0;
            item.SubItems.Add(hasImages
                ? $"{r.ImagesNew} / {r.ImagesReused} / {r.ImagesFailed}" + (r.ExcludedSmall > 0 ? $"  (исключено маленьких: {r.ExcludedSmall})" : "")
                : "");
            item.SubItems.Add(FormatDuration(r.Seconds));
            lstHistory.Items.Add(item);
        }
    }

    // ---------- Прогресс: проценты с долями, прошло / осталось / во сколько закончится, текущий этап ----------

    private void BeginProgress()
    {
        ShowProgressArea(true);
        if (baseTitle.Length == 0) baseTitle = Text;
        overallPercent = 0;
        smoothedTotalSec = 0;
        statusBase = "";
        stageText = "";
        runWatch = System.Diagnostics.Stopwatch.StartNew();
        progress.Value = 0;
        lblPercent.Text = "0,0 %";
        lblTimes.Text = "Прошло 00:00   •   Осталось: считаю…";
        progressTimer.Start();
    }

    /// <summary>Конец запуска: заполняет итоговые подписи. completed = false — остановлено или ошибка.</summary>
    private void FinishProgress(bool completed)
    {
        progressTimer.Stop();
        double elapsed = runWatch?.Elapsed.TotalSeconds ?? 0;
        runWatch = null;
        if (baseTitle.Length > 0) Text = baseTitle;
        if (completed)
        {
            progress.Value = progress.Maximum;
            lblPercent.Text = "100 %";
            lblTimes.Text = $"Готово за {FormatClock(elapsed)}";
        }
        else
        {
            progress.Value = 0;
            lblPercent.Text = "";
            lblTimes.Text = $"Остановлено через {FormatClock(elapsed)}";
        }
    }

    private void StopProgressTimer()
    {
        progressTimer.Stop();
        runWatch = null;
        if (baseTitle.Length > 0) Text = baseTitle;
    }

    // Строка журнала — текущий этап (служебные заголовки сетей пропускаем)
    private void NoteStage(string s)
    {
        s = s.Trim();
        if (s.Length == 0 || s.StartsWith("=====") || s.StartsWith("#####") || s.StartsWith("---")) return;
        stageText = s.Length > 120 ? s[..120] + "…" : s;
    }

    private void OnProgressTick(object? sender, EventArgs e)
    {
        if (runWatch == null) return;
        double pct = Math.Clamp(overallPercent, 0, 100);
        progress.Value = Math.Clamp((int)Math.Round(pct * 10), 0, progress.Maximum);
        lblPercent.Text = $"{pct:0.0} %";
        Text = $"{baseTitle} — {pct:0.0} %";   // процент виден и на кнопке панели задач

        double elapsed = runWatch.Elapsed.TotalSeconds;
        string times = $"Прошло {FormatClock(elapsed)}";
        if (pct >= 1.0 && elapsed >= 3)
        {
            // Оценка полного времени = прошло / доля выполненного; сглаживаем, чтобы цифры не прыгали
            double estimate = elapsed / (pct / 100.0);
            smoothedTotalSec = smoothedTotalSec <= 0 ? estimate : smoothedTotalSec * 0.9 + estimate * 0.1;
            double remain = Math.Max(0, smoothedTotalSec - elapsed);
            times += $"   •   Осталось ≈ {FormatClock(remain)}   •   Закончится ≈ {DateTime.Now.AddSeconds(remain):HH:mm}";
        }
        else times += "   •   Осталось: считаю…";
        lblTimes.Text = times;

        lblStatus.Text = stageText.Length > 0 ? $"{statusBase} — {stageText}" : statusBase;
    }

    private static string FormatClock(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.TotalHours >= 1 ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}" : $"{ts.Minutes:00}:{ts.Seconds:00}";
    }

    private async Task StartAsync(RunKind kind, IReadOnlyList<NetworkConfig>? only = null)
    {
        if (busy) return;
        var nets = only?.ToList() ?? CheckedNetworks();
        if (nets.Count == 0)
        {
            MessageBox.Show(this, "Отметьте галочкой хотя бы одну сеть.", Text);
            return;
        }

        SetBusy(true);
        tabs.SelectedTab = tabLog;
        log.Clear();
        BeginProgress();
        cts = new CancellationTokenSource();
        var token = cts.Token;
        var st = store.Settings;
        bool dry = kind is RunKind.Preview or RunKind.Analyze;   // предрасчёт и анализ ничего не записывают
        ClearErrors();

        // Режим для слабого ПК: пониженный приоритет, чтобы компьютер не «ложился»
        var process = System.Diagnostics.Process.GetCurrentProcess();
        var oldPriority = process.PriorityClass;
        if (st.Economy)
        {
            try { process.PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal; } catch { }
        }

        var logProgress = new Progress<string>(s => { log.AppendText(s + Environment.NewLine); NoteStage(s); });
        int done = 0, skipped = 0, failed = 0;
        var uploadedLinks = new List<string>();

        try
        {
            for (int idx = 0; idx < nets.Count; idx++)
            {
                token.ThrowIfCancellationRequested();
                var net = nets[idx];
                int netIndex = idx;
                statusBase = $"{net.Name} ({idx + 1} из {nets.Count})";
                stageText = "";
                lblStatus.Text = statusBase;
                log.AppendText($"===== {net.Name} =====" + Environment.NewLine);

                var sw = System.Diagnostics.Stopwatch.StartNew();
                var runStats = new JsonRunStats();
                DateTime startedUtc = DateTime.UtcNow;
                string runStatus;
                try
                {
                    string? result = await RunNetworkAsync(net, netIndex, nets.Count, logProgress, token, kind, runStats);
                    if (result == null)
                    {
                        skipped++;
                        runStatus = net.LastStatus;
                        if (runStatus.StartsWith("Пропущена: фид старый"))
                            AddError(net.Name, "Сеть пропущена: фид не обновлялся.", "Запустите ещё раз после обновления фида или выберите в настройках сети «Всегда конвертировать».");
                        else
                            AddError(net.Name, runStatus.Length > 0 ? runStatus : "Сеть пропущена.", "Проверьте источники сети: есть ли в них файлы json/xml.");
                    }
                    else { done++; runStatus = "OK"; if (!dry) net.LastStatus = "OK"; }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)   // остановка пользователем (а не тайм-аут источника)
                {
                    RecordRun(net, kind, startedUtc, "Остановлено", sw, runStats);
                    throw;
                }
                catch (Exception ex)
                {
                    failed++;
                    var (what, todo) = Explain(ex);
                    AddError(net.Name, what, todo);
                    net.LastStatus = "Ошибка: " + ex.Message.Split('\n')[0];
                    runStatus = net.LastStatus;
                    log.AppendText("ОШИБКА: " + ex.Message + Environment.NewLine);
                }
                RecordRun(net, kind, startedUtc, runStatus, sw, runStats);
                if (runStats.Link != null) uploadedLinks.Add($"{net.Name}: {runStats.Link}");

                if (!dry) net.LastRunUtc = DateTime.UtcNow;
                store.SaveNetwork(net);
                UpdateRow(net);
                if (current != null && current.Id == net.Id) { current.SourceKind = net.SourceKind; ApplyFormatVisibility(); }
                // «Удалять скачанные исходные файлы»: только после успешной сборки (не после предрасчёта, анализа и ошибки)
                if (!st.KeepSources && !dry && runStatus == "OK") cache.Clear(net.Slug);
            }

            FinishProgress(true);
            lblStatus.Text = $"Готово: обработано {done}, пропущено {skipped}, с ошибкой {failed}.";
            if (!dry)
            {
                string where;
                if (uploadedLinks.Count > 0)
                {
                    where = "JSON загружен на S3:\n" + string.Join("\n", uploadedLinks.Take(10)) +
                            (uploadedLinks.Count > 10 ? $"\n… и ещё {uploadedLinks.Count - 10}" : "") +
                            (st.KeepLocalJson ? $"\n\nЛокальная копия: {st.OutputDir}" : "");
                }
                else where = $"Папка результатов: {st.OutputDir}\n(Excel — в папке сети, JSON — в её подпапке json)";
                if (errorCount > 0) where += $"\n\nПроблемы ({errorCount}): смотрите вкладку «Ошибки».";
                MessageBox.Show(this, lblStatus.Text + "\n\n" + where, Text);
                if (errorCount > 0) tabs.SelectedTab = tabErrors;
            }
            else if (errorCount > 0) tabs.SelectedTab = tabErrors;
        }
        catch (OperationCanceledException)
        {
            FinishProgress(false);
            lblStatus.Text = "Остановлено.";
            log.AppendText("■ Остановлено пользователем." + Environment.NewLine);
        }
        finally
        {
            if (st.Economy)
            {
                try { process.PriorityClass = oldPriority; } catch { }
            }
            StopProgressTimer();
            cts?.Dispose();
            cts = null;
            SetBusy(false);
        }
    }

    /// <summary>Окно «Старый фид». Возвращает 0 — пропустить сеть, 1 — все файлы, 2 — только актуальные.</summary>
    private int AskStaleChoice(NetworkConfig net, string detail, int fresh, int total, int staleDays)
    {
        var page = new TaskDialogPage
        {
            Caption = "Старый фид",
            Heading = staleDays <= 1
                ? $"Сеть «{net.Name}»: фид старый (не обновлялся сегодня)."
                : $"Сеть «{net.Name}»: фид старый (не обновлялся {staleDays} дн. и больше).",
            Text = detail,
            Icon = TaskDialogIcon.Warning,
            AllowCancel = true
        };
        // Если актуальных источников нет, кнопка остаётся, но недоступна — чтобы было видно, почему такого варианта нет
        var onlyFresh = new TaskDialogCommandLinkButton("Только актуальные",
            fresh > 0
                ? $"Обработать {fresh} из {total} источников, старые пропустить (их каталогов и магазинов в результате не будет)"
                : "Актуальных источников нет",
            enabled: fresh > 0);
        page.Buttons.Add(onlyFresh);
        var all = new TaskDialogCommandLinkButton("Все файлы, включая старые", $"Обработать все {total} источников");
        var skip = new TaskDialogCommandLinkButton("Пропустить сеть", "С этой сетью ничего не делать");
        page.Buttons.Add(all);
        page.Buttons.Add(skip);

        var result = TaskDialog.ShowDialog(this, page);
        if (result == onlyFresh) return 2;
        return result == all ? 1 : 0;
    }

    /// <summary>Обработка одной сети. null — сеть пропущена (нет источников или фид старый, и пользователь отказался).</summary>
    private async Task<string?> RunNetworkAsync(NetworkConfig net, int netIndex, int netCount,
                                                IProgress<string> logProgress, CancellationToken token, RunKind kind, JsonRunStats stats)
    {
        var st = store.Settings;
        var b = net.Build;
        // В режиме «Общий каталог» JSON-файлы сети всегда собираются в один результат (галочки в этом режиме нет)
        bool combine = b.Combine || (kind != RunKind.Excel && net.Preset == 1);

        if (net.Sources.Count == 0)
        {
            net.LastStatus = "Нет источников";
            logProgress.Report("У сети нет источников — пропускаю.");
            return null;
        }

        // 1. Актуальность фида: дешёвая проверка без скачивания
        var ages = await ProbeNetworkAsync(net, token);
        freshness[net.Id] = DescribeFreshness(net, ages);
        UpdateRow(net);

        if (ages.Count == 0)
        {
            net.LastStatus = "Нет файлов в источниках";
            logProgress.Report("В источниках не найдено файлов (json/xml/yml) — пропускаю.");
            return null;
        }
        if (combine && kind == RunKind.Excel && ages.Count < 2)
        {
            net.LastStatus = "Для объединения нужно 2+ файла";
            logProgress.Report("Для объединения нужно минимум два файла — пропускаю.");
            return null;
        }

        int staleDays = Freshness.EffectiveDays(net, st);
        var stale = ages.Where(a => Freshness.IsStale(a.Age, staleDays)).ToList();
        if (stale.Count > 0)
        {
            string detail = string.Join("\n", stale.Take(6).Select(a =>
                $"• {(a.Source.Label ?? SourceTitle(a.Source.Source))}: {Freshness.Describe(a.Age)}")) +
                (stale.Count > 6 ? $"\n… и ещё {stale.Count - 6}" : "");
            logProgress.Report($"Фид старый ({stale.Count} из {ages.Count} источников).");

            // 0 — пропустить сеть, 1 — все файлы, 2 — только актуальные
            int choice = net.StaleAction switch
            {
                StaleAction.AlwaysConvert => 1,
                StaleAction.AlwaysSkip => 0,
                _ => AskStaleChoice(net, detail, ages.Count - stale.Count, ages.Count, staleDays)
            };
            if (choice == 0)
            {
                net.LastStatus = "Пропущена: фид старый";
                logProgress.Report("Пропускаю: фид старый.");
                return null;
            }
            if (choice == 2)
            {
                ages = ages.Where(a => !Freshness.IsStale(a.Age, staleDays)).ToList();
                logProgress.Report($"Беру только актуальные источники: {ages.Count} из {ages.Count + stale.Count}.");
                if (combine && kind == RunKind.Excel && ages.Count < 2)
                {
                    net.LastStatus = "Для объединения нужно 2+ файла";
                    logProgress.Report("Для объединения нужно минимум два файла — пропускаю.");
                    return null;
                }
            }
        }
        foreach (var a in ages.Where(a => !a.Probe.Ok))
            logProgress.Report($"Предупреждение: не удалось проверить {a.Source.Source}: {a.Probe.Error}");

        // 2. Исходные файлы: из кэша или скачать, если изменились
        var local = new List<(NetworkSource Src, string Path)>();
        foreach (var a in ages)
        {
            token.ThrowIfCancellationRequested();
            logProgress.Report(a.Source.Label ?? SourceTitle(a.Source.Source));
            var c = await cache.GetAsync(net.Slug, a.Source.Source, false, logProgress, token, a.Probe.Ok ? a.Probe : null, net.GetAuth());
            local.Add((a.Source, c.Path));
        }
        // Запоминаем формат источников сети: от него зависит, какие настройки показывает окно
        if (local.Count > 0)
        {
            int xmlCount = local.Count(x => Converter.LooksLikeXml(x.Path));
            net.SourceKind = xmlCount == 0 ? 1 : xmlCount == local.Count ? 2 : 3;
        }

        // 3. Настройки сети -> параметры конвертации
        var mode = (PriceMode)Math.Clamp(b.PriceMode, 0, 3);
        // Excel: своя разбивка и свой лимит (окно «Настройки Excel»); если не заданы — как в настройках JSON
        var regionMode = (RegionMode)Math.Clamp(kind == RunKind.Excel ? (b.ExcelGeoMode ?? b.GeoMode) : b.GeoMode, 0, 4);
        int maxProducts = kind == RunKind.Excel ? (b.ExcelLimit ?? b.Limit) : b.Limit;
        if (kind != RunKind.Excel && regionMode is RegionMode.PerRegion or RegionMode.PerShop)
        {
            // JSON всегда один файл (регионы и адреса остаются каталогами внутри него)
            regionMode = regionMode == RegionMode.PerRegion ? RegionMode.RegionsMerged : RegionMode.Ignore;
        }
        var recodeOptions = BuildRecode(b);

        // Выгрузка на исходящий S3 (JSON и картинки); для Excel и предрасчёта загрузки JSON нет
        JsonS3Options? s3opt = null;
        if (kind is not (RunKind.Excel or RunKind.Analyze) && (net.UploadToS3 || net.ImagesToS3))
        {
            var outConn = st.S3Output;
            if (outConn == null || !outConn.IsConfigured)
                throw new InvalidOperationException("Не настроено исходящее подключение S3: Настройки → вкладка «S3: исходящий».");
            string root = outConn.RootFolder.Trim().Trim('/');
            string folder = root.Length > 0 ? root + "/" + net.Slug : net.Slug;
            s3opt = new JsonS3Options(outConn, folder, net.ImagesToS3, kind == RunKind.Json && net.UploadToS3, st.Threads, st.KeepLocalJson, net.ExcludeSmallImages);
        }

        // Excel лежит в папке сети, JSON — в её подпапке json
        string baseDir = kind == RunKind.Excel
            ? Path.Combine(st.OutputDir, net.Slug)
            : Path.Combine(st.OutputDir, net.Slug, "json");
        decimal spread = b.SpreadOff ? 100000m : b.Spread;
        var ymlOpt = new JsonYmlOptions(net.YmlConditions, net.YmlDays, Freshness.Today(st));
        var limitMode = (LimitMode)Math.Clamp(net.LimitMode, 0, 1);

        // YML-источники с заданным target — отдельные каталоги с этим target: собираются отдельными частями,
        // затем все части склеиваются в один JSON
        var ymlTargets = kind == RunKind.Excel
            ? new List<(NetworkSource Src, string Path)>()
            : local.Where(x => !string.IsNullOrWhiteSpace(x.Src.Region) && Converter.LooksLikeXml(x.Path)).ToList();
        bool mergeParts = ymlTargets.Count > 0;
        var rest = mergeParts ? local.Where(x => !ymlTargets.Contains(x)).ToList() : local;
        string workDir = mergeParts ? Path.Combine(baseDir, "_parts") : baseDir;
        var s3Items = mergeParts && s3opt != null ? s3opt with { UploadJson = false } : s3opt;
        var items = new List<ConvertOptions>();

        // Для JSON объединение работает, когда в сети два и больше файлов; для Excel — как раньше
        if (rest.Count > 0 && combine && (kind == RunKind.Excel || rest.Count >= 2))
        {
            var feeds = rest
                .Select(x => new FeedSource(x.Path, x.Src.Label ?? SourceTitle(x.Src.Source), x.Src.Region))
                .ToList();
            items.Add(new ConvertOptions(
                rest[0].Path, workDir, spread, mode, b.PartMb, b.Zip, maxProducts, b.Merge, b.ShopFilter, b.ShopPercent,
                regionMode, recodeOptions, st.Threads, st.Economy, b.PromoOnly, feeds, b.RegionBySubject,
                kind == RunKind.Excel
                    ? null
                    : new JsonBuildOptions(b.Limit, limitMode, net.Slug, s3Items, stats, ymlOpt, net.AllowRepeats, net.CatalogDays, net.Preset == 1, net.PreferPromo), TypePrefixMode: net.TypePrefixMode));
        }
        else
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var x in rest)
            {
                string dir = workDir;
                string fileName = net.Slug;
                if (local.Count > 1)
                {
                    string name = x.Src.Label != null ? SafeName(x.Src.Label) : SourceTitle(x.Src.Source);
                    string unique = name;
                    int k = 2;
                    while (!used.Add(unique)) unique = $"{name} ({k++})";
                    dir = Path.Combine(workDir, unique);
                    fileName = unique;
                }

                var json = kind == RunKind.Excel
                    ? null
                    : new JsonBuildOptions(b.Limit, limitMode, fileName, s3Items, stats, ymlOpt, net.AllowRepeats, net.CatalogDays, net.Preset == 1, net.PreferPromo);
                items.Add(new ConvertOptions(
                    x.Path, dir, spread, mode, b.PartMb, b.Zip, maxProducts, b.Merge, b.ShopFilter, b.ShopPercent,
                    regionMode, recodeOptions, st.Threads, st.Economy, b.PromoOnly, null, b.RegionBySubject, json, TypePrefixMode: net.TypePrefixMode));
            }
        }

        // Каждый YML с target — своя часть: один каталог с этим target, товары по названию, цена по режиму «Цена»
        int partNo = 0;
        foreach (var t in ymlTargets)
        {
            partNo++;
            string target = t.Src.Region!.Trim();
            var ymlTarget = new JsonYmlOptions(net.YmlConditions, net.YmlDays, Freshness.Today(st), target);
            items.Add(new ConvertOptions(
                t.Path, workDir, spread, mode, b.PartMb, b.Zip, maxProducts, b.Merge, b.ShopFilter, b.ShopPercent,
                regionMode, recodeOptions, st.Threads, st.Economy, b.PromoOnly, null, b.RegionBySubject,
                new JsonBuildOptions(b.Limit, limitMode, $"yml_target_{partNo}", s3Items, stats, ymlTarget,
                                     net.AllowRepeats, net.CatalogDays, true, net.PreferPromo), TypePrefixMode: net.TypePrefixMode));
        }
        if (mergeParts)
            logProgress.Report($"YML с заданным target: {ymlTargets.Count} — каждый станет отдельным каталогом, части склеиваются в один JSON.");

        var percent = new Progress<double>(p => overallPercent = Math.Clamp((netIndex * 100.0 + p) / netCount, 0, 100));

        // Предрасчёт и анализ: сразу говорим, считаются файлы сети вместе или по отдельности
        if (kind is RunKind.Analyze or RunKind.Preview)
        {
            if (items.Count == 1 && items[0].Feeds != null)
                logProgress.Report($"Файлы сети считаются вместе: {items[0].Feeds!.Count} — общий отчёт по сети.");
            else if (local.Count > 1 && !combine)
                logProgress.Report($"Файлы сети считаются по отдельности: отчётов {items.Count}. Общий итог по сети даёт галочка «Объединить файлы сети в один результат».");
        }

        // 4. Анализ сети: читаем всё без фильтров и выдаём отчёт с рекомендациями по настройкам
        if (kind == RunKind.Analyze)
        {
            foreach (var item in items)
            {
                if (items.Count > 1) logProgress.Report($"--- {item.Json!.FileName} ---");
                var lines = await Task.Run(() => Converter.AnalyzeNetworkAsync(item, logProgress, percent, token));
                foreach (var line in lines) logProgress.Report(line);
            }
            net.LastStatus = "Анализ выполнен";
            return "analyze";
        }

        // 4a. Предрасчёт: ничего не записываем и не скачиваем
        if (kind == RunKind.Preview)
        {
            foreach (var item in items)
            {
                if (items.Count > 1) logProgress.Report($"--- {item.Json!.FileName} ---");
                var pv = await Task.Run(() => Converter.PreviewJsonAsync(item, logProgress, percent, token));
                ReportPreview(pv, b, logProgress);
                stats.Files += pv.Rows.Count(r => r.Offers > 0);
                stats.Offers += pv.Rows.Sum(r => r.Offers);
                stats.Catalogs += pv.Rows.Sum(r => r.Catalogs);
            }
            if (mergeParts)
                logProgress.Report($"Итоговый JSON склеивается из {items.Count} частей: всего офферов {stats.Offers}, каталогов {stats.Catalogs}.");
            net.LastStatus = "Предрасчёт выполнен";
            return "preview";
        }

        // 4b. Сборка JSON или выгрузка в Excel
        string result = await Task.Run(() => Converter.RunBatchAsync(items, logProgress, percent, token));
        logProgress.Report(result);

        if (mergeParts)
        {
            var partFiles = Directory.Exists(workDir)
                ? Directory.GetFiles(workDir, "*.json", SearchOption.AllDirectories)
                    .OrderBy(f => Path.GetFileName(f).StartsWith("yml_target_", StringComparison.Ordinal) ? 1 : 0)
                    .ThenBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();
            if (partFiles.Count == 0)
                throw new InvalidOperationException("После отбора и лимита не осталось офферов ни в одной части.");
            if (partFiles.Count < items.Count)
                AddError(net.Name, $"Собрано частей {partFiles.Count} из {items.Count}: остальные пустые или с ошибкой.",
                    "Откройте «Журнал»: там причина для каждой части. Для YML с target проверьте разброс цен и лимит.");

            string merged = Path.Combine(baseDir, net.Slug + ".json");
            JsonMerge.Merge(partFiles, merged, out int mc, out int mo);
            try { Directory.Delete(workDir, true); } catch { }
            long size = new FileInfo(merged).Length;
            logProgress.Report($"Части объединены в один файл: {merged} — каталогов {mc}, офферов {mo}, {size / 1024.0 / 1024.0:F1} МБ");
            stats.Files = 1;
            stats.Offers = mo;
            stats.Catalogs = mc;
            stats.Bytes = size;

            if (s3opt != null && s3opt.UploadJson)
            {
                string key = s3opt.Folder + "/" + net.Slug + ".json";
                logProgress.Report("Загружаю JSON на S3...");
                await s3opt.Conn.CreateClient().PutFileAsync(s3opt.Conn.Bucket, key, merged, "application/json", token);
                string host = !string.IsNullOrWhiteSpace(s3opt.Conn.PublicBaseUrl)
                    ? s3opt.Conn.PublicBaseUrl.Trim().TrimEnd('/')
                    : $"https://{s3opt.Conn.Endpoint.Trim().TrimEnd('/')}/{s3opt.Conn.Bucket}";
                string link = host + "/" + SigV4.EncodePath(key);
                logProgress.Report($"Загружено: {link}");
                stats.Uploaded = true;
                stats.Link = link;
                if (!s3opt.KeepLocal)
                {
                    try { File.Delete(merged); logProgress.Report("Локальная копия удалена (оставлять её можно в Настройках)."); } catch { }
                }
            }
        }
        return result;
    }

    private static string FormatBytes(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / 1024.0 / 1024.0:F1} МБ" : $"{bytes / 1024.0:F0} КБ";

    private static void ReportPreview(JsonPreview pv, UiSettings b, IProgress<string> log)
    {
        log.Report($"В исходном файле: офферов {pv.SourceOffers}, уникальных товаров {pv.SourceProducts}, {FormatBytes(pv.SourceBytes)}");
        if (b.PromoOnly && pv.SourceOffers == 0)
            log.Report("⚠ Включён режим «только акционные», но офферов с price_old в файле нет.");

        log.Report("Результат (приблизительно):");
        log.Report($"  {"Файл",-30} {"Товаров",8} {"Офферов",8} {"Каталогов",9} {"На каталог",11} {"Размер",10}");
        foreach (var r in pv.Rows)
        {
            if (r.Problem != null && r.Offers == 0)
            {
                log.Report($"  {r.Title,-30} — {r.Problem}");
                continue;
            }
            log.Report($"  {r.Title,-30} {r.Products,8} {r.Offers,8} {r.Catalogs,9} {r.AvgPerCatalog,11} {FormatBytes(r.EstimatedBytes),10}");
            if (r.Problem != null) log.Report("    ⚠ " + r.Problem);
        }
        log.Report("Вес JSON — оценка по доле офферов; точный размер будет после сборки.");
    }
}
