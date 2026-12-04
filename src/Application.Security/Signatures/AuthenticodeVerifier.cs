using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Application.Security.Signatures;

/// <summary>
/// Vérificateur Authenticode pour Windows fondé sur l'API native WinVerifyTrust (wintrust.dll)
/// et le décodage X509Certificate2.
/// </summary>
public sealed class AuthenticodeVerifier : IAuthenticodeVerifier
{
    private const uint WTD_UI_NONE = 2;
    private const uint WTD_REVOKE_NONE = 0;
    private const uint WTD_CHOICE_FILE = 1;
    private const uint WTD_STATEACTION_IGNORE = 0;
    private const uint WTD_SAFER_FLAG = 0x00000100;
    private const uint WTD_CACHE_ONLY_URL_RETRIEVAL = 0x00001000;

    private static readonly Guid ActionGenericVerifyV2 = new("{00AAC56B-CD44-11d0-8CC2-00C04FC2AA36}");

    // Codes de retour WinVerifyTrust / CryptoAPI standard
    private const int ERROR_SUCCESS = 0;
    private const int TRUST_E_NOSIGNATURE = unchecked((int)0x800B0100);
    private const int TRUST_E_BAD_DIGEST = unchecked((int)0x80096010);
    private const int CERT_E_EXPIRED = unchecked((int)0x800B0101);
    private const int CERT_E_UNTRUSTEDTESTROOT = unchecked((int)0x800B010D);
    private const int CERT_E_UNTRUSTEDROOT = unchecked((int)0x800B0109);
    private const int CERT_E_CHAINING = unchecked((int)0x800B010A);
    private const int CERT_E_REVOKED = unchecked((int)0x800B010C);
    private const int CERT_E_REVOCATION_FAILURE = unchecked((int)0x800B010E);
    private const int TRUST_E_EXPLICIT_DISTRUST = unchecked((int)0x800B0111);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(
        IntPtr hWnd,
        ref Guid pgActionID,
        ref WINTRUST_DATA pWVTData);

    public AuthenticodeSignatureInfo Verify(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new AuthenticodeSignatureInfo
            {
                FilePath = filePath ?? "",
                Status = AuthenticodeStatus.FileNotFound,
                WinVerifyTrustResult = -1
            };
        }

        // 1. Tenter d'extraire le certificat X509 intégré (si présent)
        X509Certificate2? cert = null;
        try
        {
#pragma warning disable SYSLIB0057
            using var rawCert = X509Certificate.CreateFromSignedFile(filePath);
            if (rawCert != null)
            {
                cert = new X509Certificate2(rawCert);
            }
#pragma warning restore SYSLIB0057
        }
        catch
        {
            // Fichier non signé ou binaire sans structure Authenticode
        }

        // 2. Appel à WinVerifyTrust sous Windows
        int wvtResult = TRUST_E_NOSIGNATURE;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var fileInfo = new WINTRUST_FILE_INFO
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                    pcwszFilePath = Path.GetFullPath(filePath),
                    hFile = IntPtr.Zero,
                    pgKnownSubject = IntPtr.Zero
                };

                IntPtr pFileInfo = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
                bool structMarshaled = false;
                try
                {
                    Marshal.StructureToPtr(fileInfo, pFileInfo, false);
                    structMarshaled = true;

                    var winTrustData = new WINTRUST_DATA
                    {
                        cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                        pPolicyCallbackData = IntPtr.Zero,
                        pSIPClientData = IntPtr.Zero,
                        dwUIChoice = WTD_UI_NONE,
                        fdwRevocationChecks = WTD_REVOKE_NONE,
                        dwUnionChoice = WTD_CHOICE_FILE,
                        pFile = pFileInfo,
                        dwStateAction = WTD_STATEACTION_IGNORE,
                        hWVTStateData = IntPtr.Zero,
                        pwszURLReference = null,
                        dwProvFlags = WTD_SAFER_FLAG | WTD_CACHE_ONLY_URL_RETRIEVAL,
                        dwUIContext = 0,
                        pSignatureSettings = IntPtr.Zero
                    };

                    var actionGuid = ActionGenericVerifyV2;
                    wvtResult = WinVerifyTrust(IntPtr.Zero, ref actionGuid, ref winTrustData);
                }
                finally
                {
                    if (structMarshaled)
                        Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pFileInfo);
                    Marshal.FreeHGlobal(pFileInfo);
                }
            }
            catch
            {
                wvtResult = cert != null ? CERT_E_CHAINING : TRUST_E_NOSIGNATURE;
            }
        }
        else
        {
            // Environnement non-Windows ou test isolé : fallback via X509Chain si le certificat est lisible
            if (cert != null)
            {
                using var chain = new X509Chain();
                wvtResult = chain.Build(cert) ? ERROR_SUCCESS : CERT_E_UNTRUSTEDROOT;
            }
        }

        // Toujours garantir la libération du X509Certificate2 même si l'extraction ou le chaînage échoue
        using var ownedCert = cert;

        // 3. Classifier le statut selon le retour WinVerifyTrust et la validation de chaîne X509
        AuthenticodeStatus status;
        if (wvtResult == ERROR_SUCCESS)
        {
            status = AuthenticodeStatus.Valid;
        }
        else if (wvtResult == TRUST_E_BAD_DIGEST ||
                 wvtResult == TRUST_E_EXPLICIT_DISTRUST ||
                 wvtResult == CERT_E_REVOKED ||
                 wvtResult == CERT_E_REVOCATION_FAILURE)
        {
            status = AuthenticodeStatus.Invalid;
        }
        else if (wvtResult == TRUST_E_NOSIGNATURE && ownedCert == null)
        {
            status = AuthenticodeStatus.Unsigned;
        }
        else if (wvtResult == CERT_E_EXPIRED ||
                 wvtResult == CERT_E_UNTRUSTEDROOT ||
                 wvtResult == CERT_E_UNTRUSTEDTESTROOT ||
                 wvtResult == CERT_E_CHAINING)
        {
            status = AuthenticodeStatus.ExpiredOrUntrustedChain;
        }
        else if (ownedCert != null)
        {
            // Vérification de la chaîne de confiance avec le magasin de certificats Windows
            using var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck; // Évite les délais réseau CRL
            bool chainValid = chain.Build(ownedCert);

            if (chainValid)
            {
                status = AuthenticodeStatus.Valid;
            }
            else
            {
                bool isExpired = DateTime.Now > ownedCert.NotAfter || DateTime.Now < ownedCert.NotBefore;
                bool untrusted = chain.ChainStatus.Any(s =>
                    s.Status.HasFlag(X509ChainStatusFlags.UntrustedRoot) ||
                    s.Status.HasFlag(X509ChainStatusFlags.PartialChain));

                status = isExpired || untrusted
                    ? AuthenticodeStatus.ExpiredOrUntrustedChain
                    : AuthenticodeStatus.Invalid;
            }
        }
        else
        {
            status = AuthenticodeStatus.Unsigned;
        }

        // 4. Extraire les métadonnées du certificat
        string? publisher = null;
        string? issuer = null;
        string? subject = null;
        DateTime? validFrom = null;
        DateTime? validTo = null;
        string? thumbprint = null;
        string? algorithm = null;

        if (ownedCert != null)
        {
            publisher = ownedCert.GetNameInfo(X509NameType.SimpleName, false);
            issuer = ownedCert.GetNameInfo(X509NameType.SimpleName, true);
            subject = ownedCert.Subject;
            validFrom = ownedCert.NotBefore;
            validTo = ownedCert.NotAfter;
            thumbprint = ownedCert.Thumbprint;
            algorithm = ownedCert.SignatureAlgorithm.FriendlyName ?? ownedCert.SignatureAlgorithm.Value;
        }

        return new AuthenticodeSignatureInfo
        {
            FilePath = filePath,
            Status = status,
            Publisher = publisher,
            Issuer = issuer,
            Subject = subject,
            ValidFrom = validFrom,
            ValidTo = validTo,
            CertificateThumbprint = thumbprint,
            SignatureAlgorithm = algorithm,
            WinVerifyTrustResult = wvtResult
        };
    }
}
