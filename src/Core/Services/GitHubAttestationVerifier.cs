using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SmartVehicleAccess.Core.Services
{
    public sealed class AttestationVerificationResult
    {
        public bool Verified { get; init; }
        public string Message { get; init; } = string.Empty;
        public string? WorkflowRef { get; init; }
        public string? SourceRepository { get; init; }
        public string? CertSubject { get; init; }
    }

    /// <summary>
    /// Verifies GitHub Artifact Attestations (Sigstore Fulcio X.509 + DSSE + SLSA v1 provenance)
    /// without external dependencies or secrets committed to source.
    /// </summary>
    public sealed class GitHubAttestationVerifier
    {
        // Official Sigstore Public Good Fulcio Root & Intermediate CAs (from sigstore/root-signing trusted_root.json)
        private static readonly string[] DefaultSigstoreRootCertsB64 = new[]
        {
            "MIIB+DCCAX6gAwIBAgITNVkDZoCiofPDsy7dfm6geLbuhzAKBggqhkjOPQQDAzAqMRUwEwYDVQQKEwxzaWdzdG9yZS5kZXYxETAPBgNVBAMTCHNpZ3N0b3JlMB4XDTIxMDMwNzAzMjAyOVoXDTMxMDIyMzAzMjAyOVowKjEVMBMGA1UEChMMc2lnc3RvcmUuZGV2MREwDwYDVQQDEwhzaWdzdG9yZTB2MBAGByqGSM49AgEGBSuBBAAiA2IABLSyA7Ii5k+pNO8ZEWY0ylemWDowOkNa3kL+GZE5Z5GWehL9/A9bRNA3RbrsZ5i0JcastaRL7Sp5fp/jD5dxqc/UdTVnlvS16an+2Yfswe/QuLolRUCrcOE2+2iA5+tzd6NmMGQwDgYDVR0PAQH/BAQDAgEGMBIGA1UdEwEB/wQIMAYBAf8CAQEwHQYDVR0OBBYEFMjFHQBBmiQpMlEk6w2uSu1KBtPsMB8GA1UdIwQYMBaAFMjFHQBBmiQpMlEk6w2uSu1KBtPsMAoGCCqGSM49BAMDA2gAMGUCMH8liWJfMui6vXXBhjDgY4MwslmN/TJxVe/83WrFomwmNf056y1X48F9c4m3a3ozXAIxAKjRay5/aj/jsKKGIkmQatjI8uupHr/+CxFvaJWmpYqNkLDGRU+9orzh5hI2RrcuaQ==",
            "MIIB9zCCAXygAwIBAgIUALZNAPFdxHPwjeDloDwyYChAO/4wCgYIKoZIzj0EAwMwKjEVMBMGA1UEChMMc2lnc3RvcmUuZGV2MREwDwYDVQQDEwhzaWdzdG9yZTAeFw0yMTEwMDcxMzU2NTlaFw0zMTEwMDUxMzU2NThaMCoxFTATBgNVBAoTDHNpZ3N0b3JlLmRldjERMA8GA1UEAxMIc2lnc3RvcmUwdjAQBgcqhkjOPQIBBgUrgQQAIgNiAAT7XeFT4rb3PQGwS4IajtLk3/OlnpgangaBclYpsYBr5i+4ynB07ceb3LP0OIOZdxexX69c5iVuyJRQ+Hz05yi+UF3uBWAlHpiS5sh0+H2GHE7SXrk1EC5m1Tr19L9gg92jYzBhMA4GA1UdDwEB/wQEAwIBBjAPBgNVHRMBAf8EBTADAQH/MB0GA1UdDgQWBBRYwB5fkUWlZql6zJChkyLQKsXF+jAfBgNVHSMEGDAWgBRYwB5fkUWlZql6zJChkyLQKsXF+jAKBggqhkjOPQQDAwNpADBmAjEAj1nHeXZp+13NWBNa+EDsDP8G1WWg1tCMWP/WHPqpaVo0jhsweNFZgSs0eE7wYI4qAjEA2WB9ot98sIkoF3vZYdd3/VtWB5b9TNMea7Ix/stJ5TfcLLeABLE4BNJOsQ4vnBHJ"
        };

        private static readonly string[] DefaultSigstoreIntermediateCertsB64 = new[]
        {
            "MIICGjCCAaGgAwIBAgIUALnViVfnU0brJasmRkHrn/UnfaQwCgYIKoZIzj0EAwMwKjEVMBMGA1UEChMMc2lnc3RvcmUuZGV2MREwDwYDVQQDEwhzaWdzdG9yZTAeFw0yMjA0MTMyMDA2MTVaFw0zMTEwMDUxMzU2NThaMDcxFTATBgNVBAoTDHNpZ3N0b3JlLmRldjEeMBwGA1UEAxMVc2lnc3RvcmUtaW50ZXJtZWRpYXRlMHYwEAYHKoZIzj0CAQYFK4EEACIDYgAE8RVS/ysH+NOvuDZyPIZtilgUF9NlarYpAd9HP1vBBH1U5CV77LSS7s0ZiH4nE7Hv7ptS6LvvR/STk798LVgMzLlJ4HeIfF3tHSaexLcYpSASr1kS0N/RgBJz/9jWCiXno3sweTAOBgNVHQ8BAf8EBAMCAQYwEwYDVR0lBAwwCgYIKwYBBQUHAwMwEgYDVR0TAQH/BAgwBgEB/wIBADAdBgNVHQ4EFgQU39Ppz1YkEZb5qNjpKFWixi4YZD8wHwYDVR0jBBgwFoAUWMAeX5FFpWapesyQoZMi0CrFxfowCgYIKoZIzj0EAwMDZwAwZAIwPCsQK4DYiZYDPIaDi5HFKnfxXx6ASSVmERfsynYBiX2X6SJRnZU84/9DZdnFvvxmAjBOt6QpBlc4J/0DxvkTCqpclvziL6BCCPnjdlIB3Pu3BxsPmygUY7Ii2zbdCdliiow="
        };

        private readonly X509Certificate2Collection _trustedRoots;
        private readonly X509Certificate2Collection _intermediates;

        public GitHubAttestationVerifier(
            X509Certificate2Collection? customRoots = null,
            X509Certificate2Collection? customIntermediates = null)
        {
            if (customRoots != null)
            {
                _trustedRoots = customRoots;
                _intermediates = customIntermediates ?? new X509Certificate2Collection();
            }
            else
            {
                _trustedRoots = new X509Certificate2Collection();
                foreach (string b64 in DefaultSigstoreRootCertsB64)
                {
                    _trustedRoots.Add(X509CertificateLoader.LoadCertificate(Convert.FromBase64String(b64)));
                }

                _intermediates = new X509Certificate2Collection();
                foreach (string b64 in DefaultSigstoreIntermediateCertsB64)
                {
                    _intermediates.Add(X509CertificateLoader.LoadCertificate(Convert.FromBase64String(b64)));
                }
            }
        }

        public async Task<AttestationVerificationResult> FetchAndVerifyAsync(
            HttpClient http,
            string owner,
            string repo,
            string sha256Hex,
            string expectedBranchRef,
            CancellationToken ct = default)
        {
            string digestLower = sha256Hex.Trim().ToLowerInvariant();
            string apiUrl = $"https://api.github.com/repos/{owner}/{repo}/attestations/sha256:{digestLower}";

            using var resp = await http.GetAsync(apiUrl, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new AttestationVerificationResult
                {
                    Verified = false,
                    Message = $"GitHub attestation endpoint returned HTTP {(int)resp.StatusCode} for sha256:{digestLower}."
                };
            }

            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("attestations", out var attArray) || attArray.ValueKind != JsonValueKind.Array || attArray.GetArrayLength() == 0)
            {
                return new AttestationVerificationResult
                {
                    Verified = false,
                    Message = "No GitHub attestations found for this release package."
                };
            }

            string expectedRepoUrl = $"https://github.com/{owner}/{repo}";
            string lastErr = "No valid SLSA provenance bundle matched.";

            foreach (JsonElement item in attArray.EnumerateArray())
            {
                string? bundleJson = null;
                if (item.TryGetProperty("bundle", out var inlineBundle) && inlineBundle.ValueKind == JsonValueKind.Object)
                {
                    bundleJson = inlineBundle.GetRawText();
                }
                else if (item.TryGetProperty("bundle_url", out var urlEl) && urlEl.ValueKind == JsonValueKind.String)
                {
                    string? bundleUrl = urlEl.GetString();
                    if (!string.IsNullOrWhiteSpace(bundleUrl) && Uri.TryCreate(bundleUrl, UriKind.Absolute, out var bUri) && bUri.Scheme == Uri.UriSchemeHttps)
                    {
                        byte[] rawBytes = await http.GetByteArrayAsync(bUri, ct).ConfigureAwait(false);
                        bundleJson = DecodeBundleBytes(rawBytes);
                    }
                }

                if (string.IsNullOrWhiteSpace(bundleJson)) continue;

                foreach (string line in bundleJson.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var res = VerifyBundle(line, digestLower, expectedRepoUrl, expectedBranchRef);
                    if (res.Verified) return res;
                    lastErr = res.Message;
                }
            }

            return new AttestationVerificationResult
            {
                Verified = false,
                Message = lastErr
            };
        }

        public static string DecodeBundleBytes(byte[] rawBytes)
        {
            if (rawBytes.Length == 0) return string.Empty;
            // Raw JSON starts with '{'
            if (rawBytes[0] == (byte)'{')
            {
                return Encoding.UTF8.GetString(rawBytes);
            }
            byte[] decoded = DecompressSnappyBlock(rawBytes);
            return Encoding.UTF8.GetString(decoded);
        }

        public static byte[] DecompressSnappyBlock(byte[] input)
        {
            int idx = 0;
            int shift = 0;
            ulong expectedLen = 0;
            while (idx < input.Length)
            {
                byte b = input[idx++];
                expectedLen |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) break;
                shift += 7;
                if (shift > 35) throw new InvalidDataException("Invalid Snappy varint.");
            }

            var output = new List<byte>((int)Math.Min(expectedLen, 8 * 1024 * 1024));
            while (idx < input.Length)
            {
                byte tag = input[idx++];
                int kind = tag & 0x03;
                if (kind == 0)
                {
                    int lenCode = tag >> 2;
                    int length;
                    if (lenCode < 60)
                    {
                        length = lenCode + 1;
                    }
                    else
                    {
                        int byteCount = lenCode - 59;
                        if (idx + byteCount > input.Length) throw new InvalidDataException("Truncated Snappy literal length.");
                        length = 0;
                        for (int k = 0; k < byteCount; k++)
                        {
                            length |= input[idx++] << (8 * k);
                        }
                        length += 1;
                    }
                    if (idx + length > input.Length) throw new InvalidDataException("Truncated Snappy literal data.");
                    for (int k = 0; k < length; k++) output.Add(input[idx++]);
                }
                else if (kind == 1)
                {
                    if (idx >= input.Length) throw new InvalidDataException("Truncated Snappy copy-1.");
                    int length = ((tag >> 2) & 0x07) + 4;
                    int offset = ((tag >> 5) << 8) | input[idx++];
                    CopyFromBack(output, offset, length);
                }
                else if (kind == 2)
                {
                    if (idx + 2 > input.Length) throw new InvalidDataException("Truncated Snappy copy-2.");
                    int length = (tag >> 2) + 1;
                    int offset = input[idx] | (input[idx + 1] << 8);
                    idx += 2;
                    CopyFromBack(output, offset, length);
                }
                else
                {
                    if (idx + 4 > input.Length) throw new InvalidDataException("Truncated Snappy copy-4.");
                    int length = (tag >> 2) + 1;
                    int offset = input[idx] | (input[idx + 1] << 8) | (input[idx + 2] << 16) | (input[idx + 3] << 24);
                    idx += 4;
                    CopyFromBack(output, offset, length);
                }
            }

            return output.ToArray();
        }

        private static void CopyFromBack(List<byte> output, int offset, int length)
        {
            if (offset <= 0 || offset > output.Count) throw new InvalidDataException("Invalid Snappy back-reference offset.");
            for (int k = 0; k < length; k++)
            {
                output.Add(output[output.Count - offset]);
            }
        }

        public static byte[] ComputeDssePae(string payloadType, byte[] payloadBytes)
        {
            string prefix = $"DSSEv1 {Encoding.UTF8.GetByteCount(payloadType)} {payloadType} {payloadBytes.Length} ";
            byte[] prefixBytes = Encoding.UTF8.GetBytes(prefix);
            byte[] result = new byte[prefixBytes.Length + payloadBytes.Length];
            Buffer.BlockCopy(prefixBytes, 0, result, 0, prefixBytes.Length);
            Buffer.BlockCopy(payloadBytes, 0, result, prefixBytes.Length, payloadBytes.Length);
            return result;
        }

        public AttestationVerificationResult VerifyBundle(
            string bundleJson,
            string expectedSha256Hex,
            string expectedRepoUrl,
            string expectedBranchRef)
        {
            try
            {
                using var doc = JsonDocument.Parse(bundleJson);
                var root = doc.RootElement;

                if (!root.TryGetProperty("dsseEnvelope", out var env) || !root.TryGetProperty("verificationMaterial", out var vm))
                {
                    return new AttestationVerificationResult { Verified = false, Message = "Bundle missing dsseEnvelope or verificationMaterial." };
                }

                // 1. Load leaf & chain certificates
                var chainCerts = new List<X509Certificate2>();
                if (vm.TryGetProperty("certificate", out var singleCert) && singleCert.TryGetProperty("rawBytes", out var singleB64))
                {
                    chainCerts.Add(X509CertificateLoader.LoadCertificate(Convert.FromBase64String(singleB64.GetString()!)));
                }
                else if (vm.TryGetProperty("x509CertificateChain", out var chainObj) && chainObj.TryGetProperty("certificates", out var certArr))
                {
                    foreach (var c in certArr.EnumerateArray())
                    {
                        if (c.TryGetProperty("rawBytes", out var cb))
                        {
                            chainCerts.Add(X509CertificateLoader.LoadCertificate(Convert.FromBase64String(cb.GetString()!)));
                        }
                    }
                }

                if (chainCerts.Count == 0)
                {
                    return new AttestationVerificationResult { Verified = false, Message = "Bundle contains no X.509 signing certificate." };
                }

                X509Certificate2 leaf = chainCerts[0];

                // 2. Verify X.509 chain strictly against pinned Sigstore Fulcio Root CAs
                using (var chain = new X509Chain())
                {
                    chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                    chain.ChainPolicy.CustomTrustStore.AddRange(_trustedRoots);
                    chain.ChainPolicy.ExtraStore.AddRange(_intermediates);
                    for (int i = 1; i < chainCerts.Count; i++) chain.ChainPolicy.ExtraStore.Add(chainCerts[i]);
                    chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                    // Fulcio leaf certs are intentionally short-lived ephemeral OIDC certs bound to build timestamp
                    chain.ChainPolicy.VerificationFlags = X509VerificationFlags.IgnoreNotTimeValid;

                    if (!chain.Build(leaf))
                    {
                        string statuses = string.Join("; ", chain.ChainStatus.Select(s => s.StatusInformation.Trim()));
                        return new AttestationVerificationResult
                        {
                            Verified = false,
                            CertSubject = leaf.Subject,
                            Message = $"Fulcio X.509 certificate chain verification failed: {statuses}"
                        };
                    }
                }

                // 3. Verify Fulcio OIDC extensions match GitHub Actions + exact repository + main branch
                if (!VerifyFulcioExtensions(leaf, expectedRepoUrl, expectedBranchRef, out string? extReason))
                {
                    return new AttestationVerificationResult
                    {
                        Verified = false,
                        CertSubject = leaf.Subject,
                        Message = extReason ?? "Fulcio certificate repository/ref policy mismatch."
                    };
                }

                // 4. Verify DSSE envelope signature with leaf certificate public key
                string payloadType = env.GetProperty("payloadType").GetString() ?? "";
                byte[] payloadBytes = Convert.FromBase64String(env.GetProperty("payload").GetString() ?? "");
                var sigs = env.GetProperty("signatures");
                if (sigs.GetArrayLength() == 0)
                {
                    return new AttestationVerificationResult { Verified = false, Message = "DSSE envelope has no signatures." };
                }

                byte[] sigBytes = Convert.FromBase64String(sigs[0].GetProperty("sig").GetString() ?? "");
                byte[] pae = ComputeDssePae(payloadType, payloadBytes);

                bool sigValid = false;
                using (ECDsa? ecdsa = leaf.GetECDsaPublicKey())
                {
                    if (ecdsa != null)
                    {
                        HashAlgorithmName hashAlg = ecdsa.KeySize >= 384 ? HashAlgorithmName.SHA384 : HashAlgorithmName.SHA256;
                        sigValid = ecdsa.VerifyData(pae, sigBytes, hashAlg, DSASignatureFormat.Rfc3279DerSequence)
                                   || ecdsa.VerifyData(pae, sigBytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
                    }
                }
                if (!sigValid)
                {
                    using RSA? rsa = leaf.GetRSAPublicKey();
                    if (rsa != null)
                    {
                        sigValid = rsa.VerifyData(pae, sigBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                    }
                }

                if (!sigValid)
                {
                    return new AttestationVerificationResult
                    {
                        Verified = false,
                        CertSubject = leaf.Subject,
                        Message = "DSSE signature verification failed."
                    };
                }

                // 5. Verify in-toto SLSA subject SHA-256 and workflow provenance repository/ref
                using var payloadDoc = JsonDocument.Parse(payloadBytes);
                var pRoot = payloadDoc.RootElement;

                string expectedLower = expectedSha256Hex.Trim().ToLowerInvariant();
                bool subjectMatched = false;
                if (pRoot.TryGetProperty("subject", out var subjects) && subjects.ValueKind == JsonValueKind.Array)
                {
                    foreach (var s in subjects.EnumerateArray())
                    {
                        if (s.TryGetProperty("digest", out var dig) && dig.TryGetProperty("sha256", out var shaEl))
                        {
                            if (string.Equals(shaEl.GetString()?.Trim(), expectedLower, StringComparison.OrdinalIgnoreCase))
                            {
                                subjectMatched = true;
                                break;
                            }
                        }
                    }
                }

                if (!subjectMatched)
                {
                    return new AttestationVerificationResult
                    {
                        Verified = false,
                        Message = $"Attestation subject SHA-256 does not match package hash {expectedLower}."
                    };
                }

                if (pRoot.TryGetProperty("predicate", out var pred)
                    && pred.TryGetProperty("buildDefinition", out var bd)
                    && bd.TryGetProperty("externalParameters", out var ep)
                    && ep.TryGetProperty("workflow", out var wf))
                {
                    string? wfRepo = wf.TryGetProperty("repository", out var wr) ? wr.GetString() : null;
                    string? wfRef = wf.TryGetProperty("ref", out var wref) ? wref.GetString() : null;

                    if (!string.Equals(wfRepo, expectedRepoUrl, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(wfRef, expectedBranchRef, StringComparison.OrdinalIgnoreCase))
                    {
                        return new AttestationVerificationResult
                        {
                            Verified = false,
                            SourceRepository = wfRepo,
                            WorkflowRef = wfRef,
                            Message = $"Workflow provenance mismatch: repo='{wfRepo}', ref='{wfRef}'."
                        };
                    }

                    return new AttestationVerificationResult
                    {
                        Verified = true,
                        SourceRepository = wfRepo,
                        WorkflowRef = wfRef,
                        CertSubject = leaf.Subject,
                        Message = $"Verified GitHub SLSA Build Provenance ({wfRepo} @ {wfRef})."
                    };
                }

                return new AttestationVerificationResult
                {
                    Verified = false,
                    Message = "Attestation payload lacks SLSA buildDefinition workflow provenance."
                };
            }
            catch (Exception ex)
            {
                return new AttestationVerificationResult
                {
                    Verified = false,
                    Message = $"Attestation verification error: {ex.Message}"
                };
            }
        }

        private static bool VerifyFulcioExtensions(
            X509Certificate2 cert,
            string expectedRepoUrl,
            string expectedBranchRef,
            out string? error)
        {
            error = null;
            string? oidcIssuer = null;
            string? sourceRepoUri = null;
            string? sourceRepoRef = null;
            string? sanText = null;

            foreach (X509Extension ext in cert.Extensions)
            {
                string oid = ext.Oid?.Value ?? "";
                string decoded = DecodeAsn1PrintableString(ext.RawData);
                if (oid == "1.3.6.1.4.1.57264.1.8" || oid == "1.3.6.1.4.1.57264.1.1") oidcIssuer = decoded;
                else if (oid == "1.3.6.1.4.1.57264.1.12") sourceRepoUri = decoded;
                else if (oid == "1.3.6.1.4.1.57264.1.14") sourceRepoRef = decoded;
                else if (oid == "2.5.29.17") sanText = Encoding.ASCII.GetString(ext.RawData);
            }

            if (!string.Equals(oidcIssuer, "https://token.actions.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
            {
                error = $"Unexpected OIDC issuer '{oidcIssuer ?? "(missing)"}'.";
                return false;
            }
            if (!string.Equals(sourceRepoUri, expectedRepoUrl, StringComparison.OrdinalIgnoreCase))
            {
                error = $"Unexpected source repository '{sourceRepoUri ?? "(missing)"}'.";
                return false;
            }
            if (!string.Equals(sourceRepoRef, expectedBranchRef, StringComparison.OrdinalIgnoreCase))
            {
                error = $"Unexpected source ref '{sourceRepoRef ?? "(missing)"}'.";
                return false;
            }
            if (string.IsNullOrEmpty(sanText) || !sanText.Contains(expectedRepoUrl, StringComparison.OrdinalIgnoreCase))
            {
                error = "Certificate SAN does not reference expected GitHub repository workflow.";
                return false;
            }
            return true;
        }

        private static string DecodeAsn1PrintableString(byte[] raw)
        {
            // Fulcio OID extensions encode either raw UTF-8/ASCII bytes or a DER UTF8String/IA5String (tag 0x0C/0x16/0x13 + length)
            if (raw.Length >= 2 && (raw[0] == 0x0C || raw[0] == 0x16 || raw[0] == 0x13))
            {
                int len = raw[1];
                int start = 2;
                if ((len & 0x80) != 0)
                {
                    int numBytes = len & 0x7F;
                    if (2 + numBytes <= raw.Length)
                    {
                        len = 0;
                        for (int i = 0; i < numBytes; i++) len = (len << 8) | raw[2 + i];
                        start = 2 + numBytes;
                    }
                }
                if (start + len <= raw.Length)
                {
                    return Encoding.UTF8.GetString(raw, start, len).Trim();
                }
            }
            return Encoding.UTF8.GetString(raw).Trim();
        }
    }
}
