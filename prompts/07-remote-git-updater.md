# Remote GitHub Auto-Update Channel and Attestation Verification

## Պահանջագիր (Prompt 07)

> git պետք է լինի օղղակ որպիսի հեռակա թարմացմ լինելու դեպքում ծրագիրը վերցնի ու ավտոմատ թարմացնի դա նա աշխատելու է windows վրայից

## Իրականացում և կատարման աղյուսակ

| # | Պահանջ | Վիճակ | Ստուգում |
| --- | --- | --- | --- |
| 1 | Անմիջական GitHub կապ (`https://github.com/RoyalArm001/Smart-Vehicle-Access`), մեկնարկի և պարբերական ավտոմատ ստուգում Windows-ի վրայից | **ավտոմատ փորձարկված** | `Desktop.ConfigureAndStartRemoteUpdateMonitor`, `UpdatesView`, `AutoUpdateModeSetting_PersistsToSqlite` |
| 2 | Թողարկումների գաղտնագրային ստորագրում CI-ում (`actions/attest-build-provenance@v4`) և Sigstore Fulcio + DSSE + SLSA ստուգում `UpdateService`-ում | **ավտոմատ փորձարկված** | `GitHubAttestationVerifier_AcceptsValidSlsaBundle_AndRejectsTamperedOrWrongRepo` |
| 3 | Ավտոմատ ներբեռնում, ստուգում, նախաթարմացման SQLite/DPAPI պատճեն, օպերատորի հաստատում և ձախողման դեպքում ավտոմատ հետվերադարձ | **ավտոմատ փորձարկված** | `UpdateFailureAndRollback_PreservesSettingsDbPlatesHistoryAndDpapiSecrets` |
