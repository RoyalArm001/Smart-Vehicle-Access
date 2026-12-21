# Complete API Integration, Security, Correlation & Violations

## Պահանջագիր (Prompt 08)

> API-ների մասը լրիվ ուղղիր ու վերջնական ավարտիր նոր տարբերակը։

## Կատարված աշխատանք և կատարման աղյուսակ

| # | Պահանջ | Վիճակ | Ստուգում |
| --- | --- | --- | --- |
| 1 | Մուտքային API պաշտպանություն (`ApiSecurityService`)՝ SHA-256 հեշավորված API բանալի, DPAPI-ով պաշտպանված HMAC-SHA256 գաղտնիք, replay nonce + 300վ ժամանակի պատուհան, rate limit և IP/դերերի ստուգում | **ավտոմատ փորձարկված** | `ApiSecurity_HmacReplayNonceRateLimitRoleAndIpAllowlist` |
| 2 | Մուտքի հարցումների, դռների իրադարձությունների և ANPR կորելյացիայի շարժիչ (`AccessCorrelationService`, `ApiGatewayProcessor`) + խախտումների գրանցում և մեկնաբանություն | **ավտոմատ փորձարկված** | `ApiCorrelationAndViolations_HandlesGrantWrongPlateMultipleUnauthorizedAndDoorTimeout` |
| 3 | Արտաքին ավտորիզացման HTTPS API կլիենտ (`ExternalApiClientService`)՝ միայն HTTPS + TLS pin + DPAPI գաղտնիք + HMAC ստորագրում + գաղտնիքների քողարկում | **ավտոմատ փորձարկված** | `ExternalOutboundApi_EnforcesHttpsSignsHmacAndImportsRequests` |
| 4 | Կամընտիր Loopback API ընդունիչ (միայն `127.0.0.1`, առանց firewall/պորտ բացելու) և WPF «API ինտեգրում», «Մուտքի հարցումներ», «Խախտումներ», «Ծանուցումներ», «Հաշվետվություններ» բաժիններ | **ավտոմատ փորձարկված** | `LoopbackApiServer_RespondsOn127001_AndEnforcesAuth` + `SmartVehicleAccess.dll --check` |
| 5 | Hikvision ISAPI XML + JSON կրկնակի վերլուծություն (ցանկերի էջավորված ընթերցում և `alertStream` JSON/XML իրադարձություններ) | **ավտոմատ փորձարկված** | `HikvisionDualJsonParsing_HandlesJsonSearchAndJsonAlertStream` |
