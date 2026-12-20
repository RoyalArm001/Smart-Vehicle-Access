# Hikvision · camera enrollment, plates and parking flow

> ապրես հիմա պետք է   կատարենք մի բան hik բաժնում պետք  է կարողանանք ավելացնել տեսախցիկը , գրելով ip , user , մինալուց հետո , մեր համակարգը միանում է  ու կարում է նրա մուտք ելիքի մեքենայի համարները բայց պետք է  թարմացնեք մի բան , նախ պետք է  լինի այլ պատուհան որտեղ կգրենք նրանց մեքենաների համարները , հետո մեր համակարգը ավտոմատ կավելացնի տեսախցիկի մեջ իսկ եթե արդեն համարանիշը ավելացված կլինի պետք է ուղակի նա ասի որ առկա է ու ցուցադրի կանաչ որ նա արդեն առկա է , դրանից հետո մենք պետք է  վերահսկենք այդ մեքենաների հոսքը դեպի մեր պարկինգ սա պահպանիր պռոմտ որպիսի հասկանանք քանի տոկոս ես կատարել այն ինչ պետք է

## Acceptance criteria (equal weight)

1. Implemented: camera form with IP, username and transient password. HTTPS Digest device information check implemented; physical verification pending.
2. Implemented: dedicated per-camera plate window, normalized local list, persistence and local duplicate handling.
3. Pending: automatically add missing plates to the camera, including device-side readback.
4. Pending: show a green existing-plate result based on the device's own list.
5. Pending: ingest entry and exit detections with timestamps and monitor actual parking flow.

Implementation by criterion: 2/5 (40%). Physical camera acceptance pending. Obtain model, firmware and matching ISAPI specification before selecting list and event operations.
