// Old MinGW versions don't have this part of the Windows SDK, so it is copied here. With MSVC this file does nothing.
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

// Windows reads this struct, so don't change it.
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
