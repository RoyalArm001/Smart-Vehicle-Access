# Hikvision Backend, ANPR Flow and Windows In-App Updater

## Պահանջագիր (Prompt 06)

> Դու աշխատում ես որպես ավագ C#/.NET ծրագրավորող Smart Vehicle Access նախագծում։
> Պահոց՝ `RoyalArm001/Smart-Vehicle-Access` (main ճյուղ)։
>
> 1. Պահպանել C# / WPF (.NET 10, Windows x64) ճարտարապետությունը՝ առանց Node.js-ի, npm-ի, բրաուզերի կամ localhost վեբ սերվերի, սարքային հաղորդակցությունը, տեղային SQLite + DPAPI պահպանումը և թարմացումը տանելով C# ծառայությունների մեջ։
> 2. Միացնել Hikvision տեսախցիկը (հասցե, HTTPS պորտ, օգտանուն, գաղտնաբառ, «Միանալ»), ցուցադրել մոդելը, firmware-ը, կապի վիճակն ու վերջին հաջող կապի ժամը, պահպանել ID-ն, անցակետը և ուղղության կարգավորումը, կիրառել փաստաթղթավորված/capability-driven ISAPI պրոֆիլներ, HTTPS վկայականի ստուգում և Windows DPAPI գաղտնիքների պահպանում։
> 3. Ավարտել համարանիշների առանձին պատուհանը՝ բնօրինակ + նորմալացված պահում, էջավորված ընթերցում, կանաչ «Արդեն առկա է տեսախցիկում» (0 գրում), արգելված ցուցակի հակասություն (0 գրում), մեկ գրառման ավելացում + հետընթերցումից հաստատում, timeout-ի դեպքում «Արդյունքը դեռ հաստատված չէ» և վերստուգում նախքան կրկին գրելը, կրկնակի սեղմման պաշտպանություն։
> 4. Գրանցել պարկինգի մուտքն ու ելքը (`alertStream` HTTPS հոսքով առանց firewall/պորտ բացելու, կամ փաստաթղթավորված ուղղորդում HTTP push-ի դեպքում), ուղղության որոշում (`Entry` / `Exit` / `Uncertain`), տեղային SQLite պահպանում, ֆիլտրեր «Մոնիթորինգ» և «Մեքենաների պատմություն» բաժիններում, կրկնված/ուշացած իրադարձությունների պաշտպանություն, կապի ընդհատումների ժամանակահատվածներ առանց ենթադրական լրացման։
> 5. Իրականացնել թարմացում Windows հավելվածից (`RoyalArm001/Smart-Vehicle-Access`), թվային տարբերակների համեմատություն (`v1.10 > v1.9`), SHA-256 + Authenticode / RSA-SHA256 ստորագրված manifest-ի ստուգում, չստուգված փաթեթի արգելափակում ու ձեռքով ներբեռնման հասանելիություն, ներբեռնման ընթացք, օպերատորի հաստատում, տվյալների պահպանում և ավտոմատ հետվերադարձ։
> 6. Ավտոմատ թեստեր և փաթեթավորված Release/CI ստուգում։

## Կատարման աղյուսակ (Compliance Matrix)

| # | Պահանջ / Չափանիշ | Վիճակ | Ստուգում / Թեստ |
| --- | --- | --- | --- |
| 1 | C# ծառայությունների շերտ (`SmartVehicleAccess.Core`), առանց Node.js/վեբ սերվերի, տեղային SQLite (`winsqlite3`) + DPAPI | **ավտոմատ փորձարկված** | `SmartVehicleAccess.Core` + `SmartVehicleAccess` (`--check`) |
| 2 | Hikvision տեսախցիկի HTTPS Digest միացում, մոդել/firmware/ժամ, անցակետ/ուղղություն, capability-driven պրոֆիլներ և չաջակցվող firmware-ի ախտորոշում | **ավտոմատ փորձարկված** · *սպասում է* (իրական սարք) | `UnsupportedFirmwareAndDpapiSecurity_NeverLeaksPassword` + `CameraManagementService` |
| 3 | HTTPS վկայականի խիստ ստուգում (կամ հաստատված SHA-256 pin) և Windows DPAPI գաղտնաբառերի պահում (0 արտահոսք XML/լոգեր/ZIP) | **ավտոմատ փորձարկված** | `UnsupportedFirmwareAndDpapiSecurity_NeverLeaksPassword` + `DpapiCredentialStore` |
| 4 | Տեսախցիկում արդեն առկա համար → կանաչ «Արդեն առկա է տեսախցիկում» + ժամ, 0 գրելու հրահանգ | **ավտոմատ փորձարկված** · *սպասում է* (իրական սարք) | `PlateAlreadyInCamera_ShowsGreenConfirmed_ZeroWriteCommands` |
| 5 | Բացակայող համար → էջավորված ընթերցում, մեկ գրառման ավելացում (առանց ամբողջ ցանկի վերագրման) + հաստատող ընթերցում | **ավտոմատ փորձարկված** · *սպասում է* (իրական սարք) | `MissingPlate_SendsOneSingleRecordAdd_AndConfirmsOnReadbackWithPagination` |
| 6 | Գրելիս timeout/կապի ընդհատում → «Արդյունքը դեռ հաստատված չէ», հաջորդ փորձից առաջ նախ ընթերցում; կրկնակի սեղմման պաշտպանություն | **ավտոմատ փորձարկված** · *սպասում է* (իրական սարք) | `TimeoutDuringWrite_MarksUnconfirmed_AndNextAttemptReadsFirstWithoutDuplicateWrite`, `RapidDoubleClick_PreventsDuplicateWriteCommands` |
| 7 | Արգելված ցուցակում առկա համար → հակասություն, 0 գրելու հրահանգ | **ավտոմատ փորձարկված** · *սպասում է* (իրական սարք) | `PlateInForbiddenBlocklist_ReportsConflict_ZeroWriteCommands` |
| 8 | Նույն ANPR իրադարձության երկու առաքում / ուշացած կրկնություն → 1 անցում, զբաղվածության ճշգրիտ հաշվարկ | **ավտոմատ փորձարկված** · *սպասում է* (իրական սարք) | `DuplicateAnprEventDelivery_CreatesSinglePassageAndSingleOccupancyDelta`, `MultipartStreamAndOutageIntervals_AndLateDuplicateEventProtection` |
| 9 | Անորոշ ուղղություն → գրանցում պատմության մեջ (`Uncertain`), 0 փոփոխություն զբաղվածության մեջ; կապի ընդհատման միջակայքեր | **ավտոմատ փորձարկված** · *սպասում է* (իրական սարք) | `UncertainDirection_RecordedInHistory_ZeroOccupancyChange`, `MultipartStreamAndOutageIntervals_AndLateDuplicateEventProtection` |
| 10 | Թարմացման տարբերակների թվային համեմատություն (`v1.10 > v1.9`), պաշտոնական URL-ների սահմանափակում | **ավտոմատ փորձարկված** | `VersionComparison_V110IsNewerThanV19_AndIgnoresPrereleases` |
| 11 | Փոփոխված կամ չստորագրված թարմացման փաթեթի մերժում (SHA-256 + Authenticode / RSA-SHA256 manifest) և ձեռքով ներբեռնում | **ավտոմատ փորձարկված** | `TamperedOrUntrustedPackage_Rejected_WhileSignedManifestPasses` |
| 12 | Թարմացում և հետվերադարձ՝ պահպանելով SQLite բազան, կարգավորումները, համարանիշները, պատմությունը և DPAPI գաղտնիքները | **ավտոմատ փորձարկված** | `UpdateFailureAndRollback_PreservesSettingsDbPlatesHistoryAndDpapiSecrets` |

### Ամփոփ հաշվարկ

- **Կոդավորված և ավտոմատ փորձարկված չափանիշներ**՝ **12 / 12 (100%)** (`dotnet test`՝ 12/12 անցած, `SmartVehicleAccess.exe --check`՝ անցած, `tools/Quality/check.py`՝ անցած)։
- **Իրական սարքով հաստատված չափանիշներ**՝ **0 / 6** սարքային կետ (**0%** — *սպասում է ֆիզիկական Hikvision տեսախցիկով ընդունման փորձարկմանը*, քանի որ ֆիզիկական տեսախցիկն այս միջավայրում միացված չէ)։
- **Թարմացման ստորագրման բանալի (Authenticode / RSA manifest)**՝ ստուգման կոդն ամբողջությամբ ներդրված և փորձարկված է, իսկ արտադրական ստորագրման վկայականի/բանալու ավելացումը GitHub Secrets-ում *սպասում է* հրատարակչի բանալու տրամադրմանը (անհրաժեշտության դեպքում չստորագրված թողարկումները հասանելի են միայն ձեռքով ներբեռնմամբ)։
