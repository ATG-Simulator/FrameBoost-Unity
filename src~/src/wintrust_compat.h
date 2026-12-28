// For old MinGW-w64 headers (v11), which lack the Windows 8 part of wintrust.h that sl_security.h needs. Copied from the Windows
// SDK 10.0.28000.0. With MSVC or a newer MinGW this adds nothing. Only fb_sl.cpp includes it, before sl_security.h.
#pragma once
#include <windows.h>
#include <wincrypt.h>
#include <wintrust.h>

#ifndef WSS_VERIFY_SPECIFIC
typedef struct WINTRUST_SIGNATURE_SETTINGS_
{
    DWORD cbStruct;
    DWORD dwIndex;
    DWORD dwFlags;
    DWORD cSecondarySigs;
    DWORD dwVerifiedSigIndex;
    PCERT_STRONG_SIGN_PARA pCryptoPolicy;
} WINTRUST_SIGNATURE_SETTINGS, *PWINTRUST_SIGNATURE_SETTINGS;

#define WSS_VERIFY_SPECIFIC 0x00000001
#define WSS_GET_SECONDARY_SIG_COUNT 0x00000002

// Goes to WinVerifyTrust, so members and order must stay as in the SDK.
typedef struct FB_WINTRUST_DATA_WIN8
{
    DWORD cbStruct;
    LPVOID pPolicyCallbackData;
    LPVOID pSIPClientData;
    DWORD dwUIChoice;
    DWORD fdwRevocationChecks;
    DWORD dwUnionChoice;
    union
    {
        struct WINTRUST_FILE_INFO_* pFile;
        struct WINTRUST_CATALOG_INFO_* pCatalog;
        struct WINTRUST_BLOB_INFO_* pBlob;
        struct WINTRUST_SGNR_INFO_* pSgnr;
        struct WINTRUST_CERT_INFO_* pCert;
    };
    DWORD dwStateAction;
    HANDLE hWVTStateData;
    WCHAR* pwszURLReference;
    DWORD dwProvFlags;
    DWORD dwUIContext;
    struct WINTRUST_SIGNATURE_SETTINGS_* pSignatureSettings;
} FB_WINTRUST_DATA_WIN8;
#define WINTRUST_DATA FB_WINTRUST_DATA_WIN8
#endif
