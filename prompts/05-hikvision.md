# Hikvision · camera enrollment, plates and parking flow

> ապրես հիմա պետք է   կատարենք մի բան hik բաժնում պետք  է կարողանանք ավելացնել տեսախցիկը , գրելով ip , user , մինալուց հետո , մեր համակարգը միանում է  ու կարում է նրա մուտք ելիքի մեքենայի համարները բայց պետք է  թարմացնեք մի բան , նախ պետք է  լինի այլ պատուհան որտեղ կգրենք նրանց մեքենաների համարները , հետո մեր համակարգը ավտոմատ կավելացնի տեսախցիկի մեջ իսկ եթե արդեն համարանիշը ավելացված կլինի պետք է ուղակի նա ասի որ առկա է ու ցուցադրի կանաչ որ նա արդեն առկա է , դրանից հետո մենք պետք է  վերահսկենք այդ մեքենաների հոսքը դեպի մեր պարկինգ սա պահպանիր պռոմտ որպիսի հասկանանք քանի տոկոս ես կատարել այն ինչ պետք է

## Acceptance criteria (equal weight)

1. Ավտոմատ փորձարկված (սպասում է իրական տեսախցիկով ստուգման) · Camera form with IP/host, HTTPS port, checkpoint, traffic direction mode, username, and DPAPI-protected password. HTTPS Digest `deviceInfo` & capability discovery (`deepinview-lpr-audit-v2`, `itc-checkpoint-lplist-v2`, or explicit unsupported diagnostic) verified in `AcceptanceTests`.
2. Ավտոմատ փորձարկված · Dedicated per-camera plate window with camera selector, original + normalized plate persistence in SQLite, duplicate prevention, and conflict checks.
3. Ավտոմատ փորձարկված (սպասում է իրական տեսախցիկով ստուգման) · Missing plates added via single-record ISAPI operation (never full-list overwrite) followed by paginated readback verification (`AddedAndVerified`), plus `UnconfirmedAfterWrite` read-first recovery after timeout.
4. Ավտոմատ փորձարկված (սպասում է իրական տեսախցիկով ստուգման) · Green `AlreadyOnDevice` state with confirmation timestamp and 0 write commands when plate exists in camera allowlist; blocklist conflict check with 0 writes.
5. Ավտոմատ փորձարկված (սպասում է իրական տեսախցիկով ստուգման) · Outbound HTTPS `alertStream` parser, SQLite passage ingestion, idempotent event deduplication, direction resolution (`Entry`/`Exit`/`Uncertain`), outage recording, and Monitoring / Vehicle History filters.

Implementation by criterion: **5/5 (100% կոդավորված և ավտոմատ փորձարկված, 0/5 իրական սարքով հաստատված — ֆիզիկական տեսախցիկով ստուգումը սպասում է)**։
Տես նաև՝ [06-hikvision-backend-and-updater.md](06-hikvision-backend-and-updater.md)։
