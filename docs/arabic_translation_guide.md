# Arabic version of the app: how texts are translated

The app runs in English (default) or Arabic. The language is chosen in the app and applies from the next start; `-lang ar` / `-lang en` on the command line override it for one run. Code, comments, logs, file formats and the methodology report stay in English.

## How it works

| Piece | File | What it does |
| --- | --- | --- |
| `L.T("text")`, `L.F($"text {value}")` | `unity/Assets/CoolCairo/Scripts/Lang/L.cs` | In English: the text unchanged. In Arabic: the translation from the tables (English if missing). |
| Tables | `unity/Assets/CoolCairo/Resources/Lang/ar/*.json` | `{"items": [{"en": "...", "ar": "...", "at": "File.cs:123"}]}` |
| Letter joining and right-to-left order | `Scripts/Lang/ArabicText.cs` | Joined letter forms, lam-alef, Unicode bidi (numbers and Latin names inside Arabic), mirrored brackets, rich-text tags kept. |
| TextMesh Pro texts (district screen) | `Scripts/Lang/ArabicTmp.cs` | Every text gets it automatically in Arabic mode: translates scene texts, joins letters, lays the line out right-to-left, aligns left-aligned text right. Font: Noto Sans Arabic (SIL Open Font License, `Resources/Lang/`). |
| IMGUI texts (globe screen) | `Scripts/Lang/ArabicGui.cs` | `ArabicGui.Label` / `ArabicGui.Button` instead of `GUI.Label` / `GUI.Button`. |
| Check | `analysis/check_arabic.py` | Every key the code uses has a translation with the same placeholders and tags. |

## Wrapping texts in the code

Wrap every text a person sees: labels, buttons, titles, notes, tooltips, popups, toasts, status lines, error messages shown on screen, ASK answers, chart titles and axes, report page text, legend text.

```csharp
title.text = L.T("Surface heat");
note.text = L.F($"{n:N0} residents in blocks above the typical temperature");
label.text = L.F($"{what}{days} (grey = {(night ? L.T("middle") : L.T("typical"))} block, {t:0.0} °C)");
```

Rules:

1. `L.T` takes one plain string literal; `L.F` takes exactly one interpolated literal (`$"..."`). Never `L.T($"...")`, never `L.F("a" + $"b")`. Literals inside the `{ }` holes are wrapped on their own.
2. One sentence in one call. If a sentence is built from pieces (`"Mostly " + list`, `a + $" ({b})"`), turn it into one `L.F($"...")` where that is easy, so the translator can reorder it. Lists joined with `", "` may stay joined; use `L.T(", ")`, it becomes `"، "`.
3. Keep the English output exactly the same: `L.T` and `L.F` return the identical string in English. Do not change wording, spacing or formats while wrapping.
4. Do not wrap: GameObject names, `Find` paths, PlayerPrefs keys, file names and paths, JSON keys, shader property names, command-line flags, topic ids, regex patterns, colour codes, `Debug.Log` messages, column headers of CSV and GeoTIFF exports (other programs read them), texts only used in comparisons.
5. A text that is both shown and used in logic (`switch` case, dictionary key, `==`, `.Replace(...)`, `.Contains(...)`): keep the English value for the logic and translate where it is shown. If code edits a shown text by matching English words (`text.Replace("vs typical block", "vs typical")`), restructure so the shorter variant comes from its own `L.F`/`L.T` call.
6. `const string` cannot call `L.T`. Wrap where it is shown, or make it `static readonly string` if it is never used in a `switch`, attribute or default parameter. `static readonly` texts are fine: the language is fixed for the whole run.
7. A call on a variable (`L.T(name)`) is allowed for texts from a fixed list (city names, measure names). Add every possible value to the table and say so in your report; `check_arabic.py` lists these calls as DYNAMIC.
8. IMGUI (`Intro/`): replace `GUI.Label(r, text, style)` with `ArabicGui.Label(r, text, style)` and `GUI.Button(r, text, style)` with `ArabicGui.Button(r, text, style)`, and wrap the texts as above. Other GUI calls that take text: pass `ArabicGui.Text(text, style, width)` and draw with `ArabicGui.Styled(style)`.
9. Self-test, demo and auto-test files (`SelfTest*.cs`, `DemoShot.cs`, `DemoRecorder.cs`, `AutoTest.cs`) stay as they are: the self-test runs in English.
10. `ToUpper()`/`ToLower()` on a translated text do nothing harmful in Arabic; leave them.

## Writing the Arabic

- **Formal Arabic (Modern Standard Arabic)**, short and plain, as in good government or university software. Buttons: short imperative or noun ("تصدير", "إغلاق").
- **Digits 0–9** only, never ٠–٩. Keep every number and placeholder.
- **No diacritics** (no tashkeel, no tanween): "حاليا", not "حاليًا".
- **Placeholders** `{0}`, `{1:0.0}`, `{2:N0}` must all appear, unchanged, in any order the sentence needs. `{{` and `}}` stay.
- **Rich-text tags** (`<color=#E8EEF6>`, `<b>`, `<size=90%>`) must all appear, unchanged, around the matching words.
- **Keyboard keys and mouse**: keys stay Latin (CTRL+Z, ESC, P, M, C, I, F11, W A S D, Q / E). Left-drag = سحب بالزر الأيسر, right-drag = سحب بالزر الأيمن, scroll = عجلة الفأرة.
- **Arrows**: keep `›` `‹` `→` as in English; `›` and `‹` and brackets are mirrored automatically when drawn right-to-left.
- **Decorative prefixes** (`01 // VIEW`, `⌜ SURFACE TEMP · AVG ⌝`, `[ROOF]`): keep the symbols, translate the words.
- **English capitals** (`OPEN 3D DISTRICT  ›`): Arabic has no capitals; translate normally, keep the spacing and arrow.
- Names that stay in Latin letters: CoolCairo, EnMAP, Landsat 8/9, Sentinel-2, ECOSTRESS, NASA, ESA, DLR, USGS, OpenStreetMap, OSM, WorldPop, GHSL, GHS-POP, Copernicus, CMIP6, ERA5-Land, Planet, Tanager, SkySat, Google, Microsoft, Meta, WRI, Esri, QGIS, ArcGIS, GeoTIFF, DXF, GeoJSON, CSV, JSON, PDF, AVI, MP4, Windows, Claude, R², RMSE, UTM, EPSG.
- Sources and licences in data credits stay as they are in English.

### Units

| English | Arabic |
| --- | --- |
| °C | °م |
| person·°C | شخص·°م |
| m, km | م، كم |
| m², km², ha | م²، كم²، هكتار |
| m³ | م³ |
| % | % |
| min, s, h | دقيقة، ث، ساعة |
| kWh, MWh, GWh | ك.و.س، م.و.س، ج.و.س |
| $1.2 M, $350 k | 1.2 مليون دولار، 350 ألف دولار (keep the `$` form if it sits inside a placeholder's format) |
| EGP | جنيه |

### Glossary

| English | Arabic |
| --- | --- |
| surface heat (view) | حرارة السطح |
| land surface temperature | درجة حرارة سطح الأرض |
| surface temperature | درجة حرارة السطح |
| air temperature | درجة حرارة الهواء |
| heat exposure | التعرض للحرارة |
| heat risk | خطر الحرارة |
| heat island | الجزيرة الحرارية |
| block (the 90 m grid square) | مربع (المربعات); block 0412 = المربع 0412 |
| typical block | المربع المعتاد |
| middle block (night) | المربع الأوسط |
| district | الحي |
| residents | السكان |
| vulnerable residents | السكان الأكثر عرضة |
| under 5 / aged 65+ | دون 5 سنوات / 65 عاما فأكثر |
| materials | المواد |
| pale roof / dark roof / dusty roof | سطح فاتح / سطح داكن / سطح مغبر |
| asphalt / paved | أسفلت / مرصوف |
| sand / bare ground | رمال / أرض جرداء |
| dark ground | أرض داكنة |
| vegetation, green | غطاء نباتي، خضرة |
| shade | ظل |
| land cover / tree canopy | الغطاء الأرضي / ظلال الأشجار |
| urban growth | النمو العمراني |
| data confidence | موثوقية البيانات |
| measure (intervention) | إجراء تبريد (إجراءات التبريد) |
| cool roofs (white paint) | أسطح باردة (طلاء أبيض) |
| cooling paint (radiative) | طلاء التبريد (الإشعاعي) |
| roof paint | طلاء الأسطح |
| street trees | أشجار الشوارع |
| cool pavements | رصف بارد |
| pocket parks | حدائق صغيرة |
| shade canopies | مظلات |
| street watering | رش الشوارع |
| Maximum cooling | أقصى تبريد |
| plan | خطة |
| targeted plan | الخطة الموجهة |
| riskiest third | الثلث الأعلى خطرا |
| hottest third | الثلث الأشد حرارة |
| Plan Review | مراجعة المخططات |
| masterplan (drawing) | مخطط عام |
| compound | مجمع سكني |
| score | التقييم (من 0 إلى 100) |
| heat model (v4) | نموذج الحرارة (v4) |
| accuracy | الدقة |
| satellite | قمر صناعي |
| scene (one satellite image) | مشهد |
| hyperspectral | فائق الطيفية |
| spectrum | الطيف |
| summer, summers ~2045 | الصيف، صيف ~2045 |
| hottest days | أشد الأيام حرارة |
| Morning 10:30 / Night | الصباح 10:30 / الليل |
| cost / water / power | التكلفة / المياه / الكهرباء |
| air-conditioning power | كهرباء التكييف |
| globe (button GLOBE) | الكرة الأرضية |
| EXIT / Stay | خروج / البقاء |
| MENU | القائمة |
| PAINT | رسم |
| UNDO / RESET | تراجع / إعادة ضبط |
| SEARCH | بحث |
| ASK | اسأل |
| DETAILS | التفاصيل |
| COMPARE | مقارنة |
| EXPORT | تصدير |
| PLAN RESULTS | نتائج الخطة |
| MORE OPTIONS | خيارات أكثر |
| CHANGE MODE | تغيير الوضع |
| Explore a city / Review a plan | استكشاف مدينة / مراجعة مخطط |
| Cancel / Close / Save / Open | إلغاء / إغلاق / حفظ / فتح |
| TESTED / CHECKS PENDING | تم اختباره / بانتظار الفحص |
| loading | جار التحميل |
| spot check | فحص عينة |
| legend (colour key) | مفتاح الألوان |
| layer | طبقة |
| view | عرض |
| report | تقرير |
| simulation | محاكاة |

### Places

| English | Arabic |
| --- | --- |
| Cairo / Nasr City / New Cairo | القاهرة / مدينة نصر / القاهرة الجديدة |
| east Cairo / Heliopolis / Abbassia | شرق القاهرة / مصر الجديدة / العباسية |
| Casablanca / Hay Mohammadi | الدار البيضاء / الحي المحمدي |
| Algiers / Bab El Oued | الجزائر / باب الوادي |
| Dubai / Al Karama | دبي / الكرامة |
| Riyadh / Al Malaz | الرياض / الملز |
| Abu Dhabi, Doha, Kuwait City, Muscat, Amman, Beirut, Baghdad, Tunis | أبوظبي، الدوحة، مدينة الكويت، مسقط، عمان، بيروت، بغداد، تونس |
| Phoenix, Paris, Hong Kong | فينيكس، باريس، هونغ كونغ |
| Egypt, MENA | مصر، الشرق الأوسط وشمال أفريقيا |

## Checking

```
cd analysis
.venv/Scripts/python.exe check_arabic.py --files UI/GameMenu.cs --skeleton ../_ar_gamemenu.json   # keys still to translate
.venv/Scripts/python.exe check_arabic.py                                                          # everything
```

The self-test (`-selftest`) runs in English; `-selftest -lang ar` adds checks of the Arabic text itself.
