using System.Text;
using System.Text.Json.Serialization;

namespace FeedForge;

/// <summary>К чему применяется лимит количества офферов: на весь результат (JSON) или на каждый каталог.</summary>
public enum LimitMode { WholeFile, PerCatalog }

/// <summary>Что делать, если фид «старый» (не обновлялся сегодня).</summary>
public enum StaleAction { Ask, AlwaysConvert, AlwaysSkip }

/// <summary>Один источник сети: ссылка или локальный файл (формат строки в диалоге: источник;название;регион).</summary>
public sealed class NetworkSource
{
    public string Source { get; set; } = "";
    public string? Label { get; set; }
    public string? Region { get; set; }
}

/// <summary>Логин и пароль для ссылок, которые отдаются только с доступом (HTTP Basic).</summary>
public sealed record SourceAuth(string Login, string Password);

/// <summary>Список сетей, который создаёт пользователь (например, «Списки на эту неделю»). Сеть может быть в нескольких списках.</summary>
public sealed class NetworkList
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
}

/// <summary>Сеть: источники + свои настройки + состояние последнего запуска. Хранится отдельным файлом.</summary>
public sealed class NetworkConfig
{
    /// <summary>Ссылки этой сети отдаются только с логином и паролем. Они применяются ко всем http/https-источникам сети.</summary>
    public bool UseAuth { get; set; }
    public string? Login { get; set; }
    /// <summary>Пароль в зашифрованном виде (шифрование Windows для текущего пользователя, как ключи S3).</summary>
    public string? PasswordEncrypted { get; set; }

    /// <summary>Включить или выключить доступ. Пароль меняется, только если передан новый.</summary>
    public void SetAuth(bool use, string login, string? newPassword)
    {
        UseAuth = use;
        if (!use)
        {
            Login = null;
            PasswordEncrypted = null;
            return;
        }
        Login = login.Trim();
        if (!string.IsNullOrEmpty(newPassword)) PasswordEncrypted = Secrets.Protect(newPassword);
    }

    /// <summary>Логин и пароль для запросов или null, если доступ не нужен или пароль не расшифровывается.</summary>
    public SourceAuth? GetAuth()
    {
        if (!UseAuth || string.IsNullOrWhiteSpace(Login) || string.IsNullOrEmpty(PasswordEncrypted)) return null;
        string password = Secrets.Unprotect(PasswordEncrypted);
        return password.Length == 0 ? null : new SourceAuth(Login!, password);
    }

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    /// <summary>Короткое имя латиницей: папка результата и (позже) папка на S3.</summary>
    public string Slug { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>Списки, в которых состоит сеть (идентификаторы из lists.json).</summary>
    public List<string> ListIds { get; set; } = new();
    public List<NetworkSource> Sources { get; set; } = new();
    public UiSettings Build { get; set; } = new();
    public int LimitMode { get; set; } = 1;   // 1 — на каждый каталог
    /// <summary>Режим отбора: 0 — как в файлах, 1 — одна цена на товар, 2 — свои настройки. Старые сети остаются на «свои».</summary>
    public int Preset { get; set; } = 2;
    /// <summary>Каталог из YML-офферов: срок действия в днях и текст условий (пусто — стандартный).</summary>
    public int YmlDays { get; set; } = 7;
    /// <summary>Срок действия каталогов из JSON: date_end = date_start + N дней (0 — как в файле).</summary>
    public int CatalogDays { get; set; }
    public string YmlConditions { get; set; } = "";
    /// <summary>YML с type="vendor.model": добавлять ли typePrefix в название. 0 — авто (не добавлять, если это категория магазина), 1 — всегда, 2 — никогда.</summary>
    public int TypePrefixMode { get; set; }
    /// <summary>Формат источников, определённый при последнем анализе или запуске: 0 — ещё неизвестен, 1 — JSON, 2 — YML, 3 — смешанные. От него зависит, какие настройки показывает окно.</summary>
    public int SourceKind { get; set; }
    /// <summary>Через сколько дней без обновления фид этой сети считается старым. 0 — как в общих настройках.</summary>
    public int StaleDays { get; set; }
    /// <summary>Загружать готовый JSON на исходящий S3.</summary>
    public bool UploadToS3 { get; set; }
    /// <summary>Сжимать картинки, класть их на S3 (папка сети/images) и подставлять ссылки в JSON.</summary>
    public bool ImagesToS3 { get; set; }
    /// <summary>Может ли один товар (название) попадать в несколько каталогов. Если нет — только в один, где меньше всего офферов.</summary>
    public bool AllowRepeats { get; set; } = true;
    /// <summary>Сначала акционные офферы (есть price_old); если их не хватает до лимита, добираются обычные.</summary>
    public bool PreferPromo { get; set; }
    /// <summary>Исключать из JSON офферы с картинкой меньше 400 px (минимум по правилам Едадил).</summary>
    public bool ExcludeSmallImages { get; set; } = true;
    public StaleAction StaleAction { get; set; } = StaleAction.Ask;
    public DateTime? LastRunUtc { get; set; }
    public string LastStatus { get; set; } = "";
}

/// <summary>Запись истории запусков сети.</summary>
public sealed class RunRecord
{
    public DateTime StartedUtc { get; set; }
    /// <summary>JSON, Excel или Предрасчёт.</summary>
    public string Kind { get; set; } = "";
    public string Status { get; set; } = "";
    public double Seconds { get; set; }
    public int Files { get; set; }
    public int Offers { get; set; }
    public int Catalogs { get; set; }
    public long Bytes { get; set; }
    public int ImagesNew { get; set; }
    public int ImagesReused { get; set; }
    public int ImagesFailed { get; set; }
    public int ExcludedSmall { get; set; }
    public bool Uploaded { get; set; }
}

/// <summary>Глобальные настройки программы (относятся к компьютеру, а не к сети).</summary>
public sealed class AppSettings
{
    public string DataDir { get; set; } = "";
    /// <summary>Выбранный в главном окне список сетей (пусто — «Все сети»).</summary>
    public string ActiveListId { get; set; } = "";
    public string CacheDir { get; set; } = "";
    /// <summary>Куда сохраняются результаты Excel (локально, на ПК).</summary>
    public string OutputDir { get; set; } = "";
    public bool KeepSources { get; set; } = true;
    /// <summary>Оставлять ли локальную копию JSON после успешной загрузки на S3 (при ошибке загрузки файл остаётся всегда).</summary>
    public bool KeepLocalJson { get; set; }
    public int TimezoneHours { get; set; } = 3;
    /// <summary>Фид считается старым, если не обновлялся столько дней и больше (1 = «не обновлён сегодня»).</summary>
    public int StaleDays { get; set; } = 1;
    public int Threads { get; set; } = 16;
    public bool Economy { get; set; }

    /// <summary>Входящие подключения S3 (откуда берём сырые фиды): до двух, только чтение.</summary>
    public List<S3Connection> S3Inputs { get; set; } = new();
    /// <summary>Исходящее подключение S3 (куда выгружаем готовый результат). Загрузка — шаг 4.</summary>
    public S3Connection? S3Output { get; set; }

    [JsonIgnore]
    public IEnumerable<S3Connection> ConfiguredInputs => S3Inputs.Where(c => c.IsConfigured);

    /// <summary>Входящее подключение по имени бакета (адрес s3://бакет/...).</summary>
    public S3Connection? FindInput(string bucket) =>
        ConfiguredInputs.FirstOrDefault(c => string.Equals(c.Bucket.Trim(), bucket, StringComparison.OrdinalIgnoreCase));

    public void Normalize()
    {
        S3Inputs ??= new List<S3Connection>();
        S3Inputs.RemoveAll(c => c is null);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(DataDir)) DataDir = Path.Combine(appData, "FeedForge", "data");
        if (string.IsNullOrWhiteSpace(CacheDir)) CacheDir = Path.Combine(local, "FeedForge", "cache");
        if (string.IsNullOrWhiteSpace(OutputDir)) OutputDir = Path.Combine(docs, "FeedForge");
        TimezoneHours = Math.Clamp(TimezoneHours, -12, 14);
        StaleDays = Math.Clamp(StaleDays, 1, 365);
        Threads = Math.Clamp(Threads, 1, 64);
    }
}

public static class Translit
{
    private static readonly Dictionary<char, string> Map = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "e", ['ж'] = "zh",
        ['з'] = "z", ['и'] = "i", ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o",
        ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u", ['ф'] = "f", ['х'] = "kh", ['ц'] = "ts",
        ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "shch", ['ъ'] = "", ['ы'] = "y", ['ь'] = "", ['э'] = "e", ['ю'] = "yu",
        ['я'] = "ya"
    };

    /// <summary>«Спар Супермаркет 3791» → «spar_supermarket_3791».</summary>
    public static string Slug(string name)
    {
        var sb = new StringBuilder();
        bool lastSep = true;
        foreach (char ch in name.Trim().ToLowerInvariant())
        {
            if (Map.TryGetValue(ch, out var t))
            {
                sb.Append(t);
                if (t.Length > 0) lastSep = false;
            }
            else if (ch is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                sb.Append(ch);
                lastSep = false;
            }
            else if (!lastSep)
            {
                sb.Append('_');
                lastSep = true;
            }
        }
        string s = sb.ToString().Trim('_');
        return s.Length == 0 ? "network" : s;
    }
}

/// <summary>Актуальность фида по дате изменения файла (без скачивания). Правило как в FeedChecker: «обновлён сегодня» или «старый на N дн.».</summary>
public static class Freshness
{
    public static DateOnly Today(AppSettings s) => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(s.TimezoneHours));

    public static int? AgeDays(DateTimeOffset? lastModified, AppSettings s)
    {
        if (lastModified is null) return null;
        var d = DateOnly.FromDateTime(lastModified.Value.UtcDateTime.AddHours(s.TimezoneHours));
        return Math.Max(0, Today(s).DayNumber - d.DayNumber);
    }

    public static bool IsStale(int? age, AppSettings s) => age is { } a && a >= s.StaleDays;

    public static bool IsStale(int? age, int staleDays) => age is { } a && a >= staleDays;

    /// <summary>Порог «старого» фида для сети: свой, если задан, иначе общий из настроек программы.</summary>
    public static int EffectiveDays(NetworkConfig n, AppSettings s) => n.StaleDays > 0 ? n.StaleDays : s.StaleDays;

    public static string Describe(int? age) => age switch
    {
        null => "дата неизвестна",
        0 => "обновлён сегодня",
        1 => "старый на 1 дн.",
        var a => $"старый на {a} дн."
    };
}
