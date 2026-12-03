using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace FeedForge;

// Чтение YML (XML).
public static partial class Converter
{
    private sealed partial class Runner
    {
        // ---------- Чтение YML (XML) ----------
        // Формат Яндекс.Маркета / Едадила: <offer id="..."><name/><price/><oldprice/><picture/>...</offer>.
        // Читается потоком, по одному офферу.
        private readonly record struct YmlOffer(string Id, string Name, string? Image, decimal Price, decimal? OldPrice);

        private sealed class YmlStats
        {
            public int Count, NotPromo, Invalid;
            public readonly Dictionary<string, int> InvalidBy = new();   // причины ошибок и сколько офферов на каждую
            public int EqualOld;                     // офферов, у которых oldprice равен price (скидки нет — берутся как обычные)
            public int PrefixOffers;                 // офферов без <name>, у которых есть typePrefix
            public bool PrefixDropped;               // typePrefix в названия этого файла не добавляется
            public string PrefixReason = "";         // почему так решено (для журнала и анализа)
            public readonly List<(string With, string Without)> NameSamples = new();   // примеры названий с typePrefix и без
        }

        // Прочитанные YML-файлы (подпись, итоги): из них анализ сети строит блок про названия
        private readonly List<(string Label, YmlStats St)> ymlReads = new();

        private static string NormName(string s) =>
            string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

        // Добавлять ли typePrefix в название. Режим «Авто»: у части магазинов в typePrefix лежит не тип товара, а название
        // категории каталога («Сухие корма», «Для дома»). Если у 90% и более проверенных офферов значение совпадает с названием
        // категории из <categories> этого же файла — это категория, и в название она не добавляется.
        // Проверяются только первые 1000 значений: файл целиком не читается. Возвращает true, если typePrefix нужно убрать.
        private bool DecidePrefix(string path, out string reason)
        {
            reason = "";
            if (opt.TypePrefixMode == 2) { reason = "typePrefix в название не добавляется (настройка «Никогда»)"; return true; }
            if (opt.TypePrefixMode == 1) { reason = "typePrefix добавляется в название (настройка «Всегда»)"; return false; }

            var categories = new HashSet<string>();
            int seen = 0, matched = 0, offersSeen = 0;
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
                using var reader = XmlReader.Create(fs, CreateXmlSettings());
                reader.MoveToContent();
                while (!reader.EOF)
                {
                    if (reader.NodeType == XmlNodeType.Element)
                    {
                        string nm = reader.Name;
                        if (nm == "category" && reader.Depth <= 3)
                        {
                            categories.Add(NormName(reader.ReadElementContentAsString()));
                            continue;
                        }
                        if (nm == "typePrefix")
                        {
                            string v = NormName(reader.ReadElementContentAsString());
                            if (v.Length > 0)
                            {
                                seen++;
                                if (categories.Contains(v)) matched++;
                            }
                            if (seen >= 1000) break;
                            continue;
                        }
                        if (nm == "offer")
                        {
                            offersSeen++;
                            if (offersSeen >= 300 && seen == 0) break;   // typePrefix в этом файле не используется
                        }
                    }
                    reader.Read();
                }
            }
            catch (XmlException) { }   // файл «грязный»: решаем по тому, что успели прочитать
            catch (IOException) { }

            if (seen == 0) return false;
            if (seen < 5) { reason = "typePrefix: значений слишком мало для автоопределения — добавляется в название"; return false; }
            if (categories.Count == 0) { reason = "typePrefix есть, но в файле нет списка категорий — добавляется в название"; return false; }
            if (matched * 10 >= seen * 9)
            {
                reason = $"typePrefix — это категория магазина (совпадает с названиями категорий файла: {matched} из {seen} значений), в название не добавляется";
                return true;
            }
            reason = $"typePrefix похож на тип товара (с категориями файла совпадает {matched} из {seen} значений), добавляется в название";
            return false;
        }

        // Читает один YML-файл и вызывает onOffer для каждого подходящего оффера
        private YmlStats ReadYmlFile(string path, Action<YmlOffer> onOffer, CancellationToken ct, Action<double>? onPercent)
        {
            var st = new YmlStats();
            st.PrefixDropped = DecidePrefix(path, out string prefixReason);
            st.PrefixReason = prefixReason;
            var samplePrefixes = new HashSet<string>();

            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16,
                                          FileOptions.SequentialScan);
            long length = Math.Max(1, fs.Length);
            using var reader = XmlReader.Create(fs, CreateXmlSettings());

            string? shopUrl = null;
            double lastPercent = -1;

            reader.MoveToContent();
            while (!reader.EOF)
            {
                if (reader.NodeType == XmlNodeType.Element)
                {
                    // Адрес магазина нужен, чтобы достроить относительные ссылки на картинки
                    if (reader.Depth == 2 && reader.Name == "url")
                    {
                        shopUrl = reader.ReadElementContentAsString().Trim();
                        continue;
                    }

                    if (reader.Name == "offer")
                    {
                        var o = (XElement)XNode.ReadFrom(reader);   // после чтения reader уже стоит на следующем узле
                        st.Count++;

                        string name = BuildYmlName(o, st.PrefixDropped);
                        if ((o.Element("name")?.Value ?? "").Trim().Length == 0)
                        {
                            string prefix = (o.Element("typePrefix")?.Value ?? "").Trim();
                            if (prefix.Length > 0)
                            {
                                st.PrefixOffers++;
                                // по одному примеру на каждое значение typePrefix, не больше шести
                                if (st.NameSamples.Count < 6 && samplePrefixes.Add(prefix))
                                {
                                    string withP = BuildYmlName(o, false), withoutP = BuildYmlName(o, true);
                                    if (withP != withoutP) st.NameSamples.Add((withP, withoutP));
                                }
                            }
                        }
                        string id = (o.Attribute("id")?.Value ?? "").Trim();

                        var price = ParseYmlPrice(o.Element("price")?.Value);
                        var oldPrice = ParseYmlPrice(o.Element("oldprice")?.Value);
                        // акция — это когда старая цена больше текущей; oldprice, равный price, скидкой не является
                        bool promo = price.HasValue && oldPrice.HasValue && oldPrice.Value > price.Value;

                        string? picture = FirstPicture(o, shopUrl);
                        // Как в FeedChecker: нужны id, название, цена больше нуля и картинка
                        string? bad = id.Length == 0 ? "YML: нет id"
                                    : name.Length == 0 ? "YML: нет названия (ни name, ни typePrefix/vendor/model)"
                                    : !(price.HasValue && price.Value > 0) ? "YML: цена не указана или не больше нуля"
                                    : (oldPrice.HasValue && oldPrice.Value > 0 && price.Value > oldPrice.Value) ? "YML: price больше oldprice"
                                    : string.IsNullOrWhiteSpace(picture) ? "YML: нет картинки (picture)"
                                    : null;
                        if (bad == null && price.HasValue && oldPrice.HasValue && oldPrice.Value == price.Value) st.EqualOld++;
                        if (bad != null)
                        {
                            st.Invalid++;
                            st.InvalidBy[bad] = st.InvalidBy.GetValueOrDefault(bad) + 1;
                        }
                        else if (opt.PromoOnly && !promo) st.NotPromo++;       // режим «только акции»: нужна скидка (oldprice больше price)
                        else
                            onOffer(new YmlOffer(id, name, picture, price.GetValueOrDefault(), promo ? oldPrice : null));   // цена здесь уже проверена: она есть и больше нуля

                        if ((st.Count & 255) == 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            if (onPercent != null)
                            {
                                double p = Math.Floor(fs.Position * 1000.0 / length) / 10.0;   // с точностью до 0,1%
                                if (p != lastPercent) { lastPercent = p; onPercent(p); }
                            }
                        }
                        continue;
                    }
                }
                reader.Read();
            }
            return st;
        }

        // Добавляет оффер в группу товара (создаёт группу при необходимости); cat — код каталога/файла (-1 — нет)
        private static void AddYmlToGroups(List<Group> list, Dictionary<string, Group> index, string key, YmlOffer o, int cat, ulong id)
        {
            if (!index.TryGetValue(key, out var grp))
            {
                grp = new Group();
                index[key] = grp;
                list.Add(grp);
            }

            if (grp.Description.Length == 0) grp.Description = o.Name;
            if (string.IsNullOrWhiteSpace(grp.ImageUrl)) grp.ImageUrl = o.Image;
            if (o.OldPrice.HasValue) grp.OldPrice ??= o.OldPrice;
            grp.Offers.Add(new PriceEntry(o.Price, cat, id, o.OldPrice.HasValue && o.OldPrice.Value > o.Price));
        }

        // Один YML-файл: магазинов и регионов в нём нет — гео задаётся в программе.
        private (List<Group> Groups, int OffersCount, GeoModel Geo) ReadGroupsXml(string path, CancellationToken ct)
        {
            var list = new List<Group>();
            var index = new Dictionary<string, Group>();

            var geo = new GeoModel();
            currentGeo = geo;
            if (opt.RegionMode != RegionMode.Ignore || opt.ShopFilter)
                log.Report("В YML нет данных о магазинах и регионах — разбивка по гео и фильтр по магазинам не применяются.");

            int nextLog = 10;
            var st = ReadYmlFile(path,
                o => AddYmlToGroups(list, index, !string.IsNullOrEmpty(o.Name) ? o.Name : (o.Id.Length > 0 ? o.Id : Guid.NewGuid().ToString("N")),
                                    o, -1, HashId(YmlId(o))),
                ct,
                p =>
                {
                    if (p >= nextLog)
                    {
                        log.Report($"Чтение товаров: {(int)p}%");
                        nextLog = (int)p / 10 * 10 + 10;
                    }
                    percent.Report(Math.Min(39.9, p * 0.4));   // чтение — первые 40% общей шкалы
                });
            foreach (var kv in st.InvalidBy) CountInvalid(kv.Key, kv.Value);
            ymlReads.Add(("", st));
            if (st.PrefixOffers > 0 && st.PrefixReason.Length > 0) log.Report("YML: " + st.PrefixReason);

            if (st.Count == 0) throw new Exception("В файле нет ни одного <offer>. Это точно YML-фид?");
            if (opt.PromoOnly)
                log.Report($"Только акционные позиции: пропущено без скидки (oldprice должен быть больше price) — {st.NotPromo} из {st.Count}");

            foreach (var g in list) g.Offers.TrimExcess();
            return (list, st.Count, geo);
        }

        // Несколько файлов в один результат (YML и/или JSON).
        // YML: каждый файл — отдельный магазин (как каталог в JSON).
        // JSON: магазины берутся из каталогов (target_shops) внутри файла; если файл вообще без гео — он один магазин.
        // Один и тот же магазин в разных файлах учитывается один раз, один и тот же товар — тоже один раз.
        // Дальше работают обычные механизмы: охват магазинов, разброс цен, один общий Excel и один набор картинок.
        private async Task<(List<Group> Groups, int OffersCount, GeoModel Geo)> ReadGroupsFeedsAsync()
        {
            var feeds = opt.Feeds!;
            WarnNoGeoData();
            var s = new ReadState();
            var list = s.List;
            var index = s.Index;
            var geo = s.Geo;
            currentGeo = geo;
            var shopIndex = s.ShopIndex;
            var regionIndex = s.RegionIndex;
            var catShops = s.CatShops;
            var catRegions = s.CatRegions;
            var usedLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var failedFeeds = new List<string>();

            string tmpFeed = Path.Combine(outDir, "_feed.tmp");
            tempJson = tmpFeed;                      // Cleanup удалит временный файл при любом исходе

            int total = feeds.Count, okFeeds = 0, totalOffers = 0, totalNotPromo = 0, totalDupShops = 0, totalSkipped = 0;
            log.Report($"Режим объединения: файлов в списке: {total}");

            PreCheckJson(feeds);

            for (int i = 0; i < total; i++)
            {
                ct.ThrowIfCancellationRequested();
                var feed = feeds[i];
                percent.Report(Math.Min(39.9, i * 40.0 / total));

                // Название должно быть уникальным, иначе два файла склеятся в один магазин
                string label = string.IsNullOrWhiteSpace(feed.Label) ? $"feed_{i + 1}" : feed.Label.Trim();
                string unique = label;
                int k = 2;
                while (!usedLabels.Add(unique)) unique = $"{label} ({k++})";

                // Товары файла собираем отдельно и добавляем в общий набор только если файл прочитан целиком
                var buffer = new List<(string Key, YmlOffer Offer)>();
                YmlStats? st = null;
                JsonFileStats? js = null;
                string? goodPath = null, goodYmlPath = null;
                try
                {
                    string path = feed.Source.Trim();
                    if (IsUrl(path) && opt.Json != null)
                        throw new InvalidOperationException("для сборки JSON нужен локальный файл");
                    if (IsUrl(path))
                    {
                        for (int attempt = 1; ; attempt++)
                        {
                            try
                            {
                                await DownloadJsonAsync(path, tmpFeed, log, ct, quiet: true);
                                break;
                            }
                            catch (Exception) when (attempt < 3 && !ct.IsCancellationRequested)
                            {
                                await Task.Delay(1000 * attempt, ct);
                            }
                        }
                        path = tmpFeed;
                    }
                    else if (!File.Exists(path))
                    {
                        throw new FileNotFoundException("файл не найден");
                    }

                    if (DetectFormat(path) == SourceFormat.Json)
                    {
                        idSalt = $"{i}|";
                        js = ReadJsonFile(s, path, unique, feed, unique, atomic: true,
                                          p => percent.Report(Math.Min(39.9, (i + p / 100.0) * 40.0 / total)));
                        goodPath = path;
                    }
                    else
                    {
                        goodYmlPath = path;
                        st = ReadYmlFile(path, o =>
                        {
                            // Товар определяется только по названию (id у одинаковых товаров бывают разными)
                            string key = !string.IsNullOrEmpty(o.Name) ? o.Name : (o.Id.Length > 0 ? o.Id : Guid.NewGuid().ToString("N"));
                            buffer.Add((key, o));
                        }, ct, p => percent.Report(Math.Min(39.9, (i + p / 100.0) * 40.0 / total)));

                        if (st.Count == 0) throw new InvalidDataException("в файле нет офферов");
                        foreach (var kv in st.InvalidBy) CountInvalid(kv.Key, kv.Value);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    log.Report($"[{i + 1}/{total}] {unique}: ПРОПУЩЕН — {ex.Message}");
                    failedFeeds.Add(feed.Region == null ? $"{feed.Source};{feed.Label}" : $"{feed.Source};{feed.Label};{feed.Region}");
                    usedLabels.Remove(unique);
                    continue;
                }
                finally
                {
                    try { if (File.Exists(tmpFeed)) File.Delete(tmpFeed); } catch { }
                }

                // ---------- JSON: файл уже добавлен в общий набор ----------
                if (js != null)
                {
                    okFeeds++;
                    jsonFiles.Add(($"{i}|", goodPath!));
                    totalOffers += js.Offers;
                    totalNotPromo += js.NotPromo;
                    totalDupShops += js.DuplicateCatalogs;
                    totalSkipped += js.SkippedDuplicate;

                    string what = js.WholeFileIsShop
                        ? "в файле нет данных о магазинах — весь файл считается одним магазином"
                        : js.Catalogs == 0 && js.DuplicateCatalogs > 0
                            ? "файл целиком повторяет уже прочитанные"
                            : $"каталогов {js.Catalogs}";
                    if (js.DuplicateCatalogs > 0)
                        what += $", повторных (уже были в других файлах) {js.DuplicateCatalogs} — пропущены";
                    log.Report($"[{i + 1}/{total}] {unique}: {what}, офферов {js.Offers}, новых товаров {js.NewProducts}");

                    if (opt.Economy) GC.Collect();   // слабый ПК: буфер файла больше не нужен
                    continue;
                }

                // ---------- YML: файл — это новый «каталог» с одним магазином (и, если задан, регионом) ----------
                int cat = catShops.Count;
                int shop = Intern(shopIndex, geo.ShopNames, unique);
                var regions = new HashSet<int>();
                if (!string.IsNullOrWhiteSpace(feed.Region))
                    regions.Add(Intern(regionIndex, geo.RegionNames, feed.Region.Trim()));

                catShops.Add(new[] { shop });
                catRegions.Add(regions.ToArray());
                foreach (var r in regions)
                {
                    if (!geo.RegionShops.TryGetValue(r, out var rs)) geo.RegionShops[r] = rs = new HashSet<int>();
                    rs.Add(shop);
                }

                string ymlSalt = $"{i}|";
                foreach (var (key, offer) in buffer) AddYmlToGroups(list, index, key, offer, cat, HashId(ymlSalt + YmlId(offer)));
                if (goodYmlPath != null) { ymlFiles.Add((ymlSalt, goodYmlPath)); ymlCats.Add(cat); }

                okFeeds++;
                totalOffers += st!.Count;
                totalNotPromo += st.NotPromo;
                ymlReads.Add((unique, st));
                string prefixNote = st.PrefixOffers > 0 && st.PrefixDropped ? ", typePrefix убран из названий" : "";
                log.Report($"[{i + 1}/{total}] {unique}: товаров {st.Count}{prefixNote}");

                if (opt.Economy && (i & 31) == 31) GC.Collect();   // слабый ПК: не даём куче разрастаться
            }

            if (okFeeds == 0) throw new Exception("Ни один файл списка не удалось прочитать.");

            if (failedFeeds.Count > 0)
            {
                if (previewOnly)
                {
                    log.Report($"⚠ Не прочитано файлов: {failedFeeds.Count} из {total}. Они не участвуют в охвате магазинов.");
                }
                else
                {
                    string failedPath = Path.Combine(outDir, "failed_feeds.txt");
                    File.WriteAllLines(failedPath, failedFeeds);
                    log.Report($"⚠ Не прочитано файлов: {failedFeeds.Count} из {total}. Они не участвуют в охвате магазинов. " +
                               $"Список для повторной загрузки: {failedPath}");
                }
            }
            if (opt.PromoOnly)
                log.Report($"Только акционные позиции: пропущено без скидки (старая цена должна быть больше текущей) — {totalNotPromo} из {totalOffers}");
            if (totalDupShops > 0)
                log.Report($"Повторяющихся магазинов пропущено: {totalDupShops} (офферов в них: {totalSkipped}). " +
                           "Каждый магазин и каждый товар учтены один раз.");

            // Магазины и регионы товара: по файлам и каталогам, в которых он встретился
            FinishGeo(s);
            ReportDerivedRegions(s);
            log.Report($"Прочитано файлов: {okFeeds}, магазинов: {geo.UsedShops.Count}" +
                       (geo.UsedRegions.Count > 0 ? $", регионов: {geo.UsedRegions.Count}" : "") +
                       $", уникальных товаров: {list.Count}");

            return (list, totalOffers, geo);
        }

        // Название оффера: <name>. У офферов type="vendor.model" его нет — по спецификации YML название складывается
        // из typePrefix, vendor и model. Часть, которая уже входит в другую (например, производитель внутри модели), не повторяется.
        // dropPrefix — не добавлять typePrefix (если без него название получилось бы пустым, он всё же используется).
        private static string BuildYmlName(XElement o, bool dropPrefix)
        {
            string name = (o.Element("name")?.Value ?? "").Trim();
            if (name.Length > 0) return name;

            string prefix = (o.Element("typePrefix")?.Value ?? "").Trim();
            var parts = new List<string>();
            foreach (var tag in new[] { "typePrefix", "vendor", "model" })
            {
                if (dropPrefix && tag == "typePrefix") continue;
                string v = (o.Element(tag)?.Value ?? "").Trim();
                if (v.Length > 0) parts.Add(v);
            }
            if (parts.Count == 0 && prefix.Length > 0) parts.Add(prefix);
            var keep = new List<string>();
            for (int i = 0; i < parts.Count; i++)
            {
                bool covered = false;
                for (int j = 0; j < parts.Count && !covered; j++)
                    if (j != i && parts[j].Contains(parts[i], StringComparison.OrdinalIgnoreCase)
                        && (parts[j].Length > parts[i].Length || j < i))
                        covered = true;
                if (!covered) keep.Add(parts[i]);
            }
            return string.Join(" ", keep);
        }

        // Первая непустая картинка оффера (в YML их может быть несколько)
        private static string? FirstPicture(XElement offer, string? shopUrl)
        {
            foreach (var pic in offer.Elements("picture"))
            {
                var url = ResolvePictureUrl(pic.Value, shopUrl);
                if (url != null) return url;
            }
            return null;
        }
    }
}
