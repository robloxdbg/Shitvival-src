<?php
// ---------------------------------------------------------------
// asset.php
// ---------------------------------------------------------------
ob_start();
ini_set('default_socket_timeout', 60);
date_default_timezone_set('UTC');

// ---------------------------------------------------------------
// Config
// ---------------------------------------------------------------
$placeIdToImpersonate = "0";
$docRoot   = rtrim($_SERVER["DOCUMENT_ROOT"], "/\\");
$cacheDir  = $docRoot . "/CachedRBLXAssets/";

$cookiePath  = $docRoot . "/DO_NOT_SHARE/DONTSHAREIDIOT.txt";
$cookiePath2 = $docRoot . "/DO_NOT_SHARE/DONTSHAREIDIOT2.txt";

$ROBLOSECURITYDATA  = file_exists($cookiePath)  ? trim(file_get_contents($cookiePath))  : "";
$ROBLOSECURITYDATA2 = file_exists($cookiePath2) ? trim(file_get_contents($cookiePath2)) : "";

// ---------------------------------------------------------------
// Parse request
// ---------------------------------------------------------------
$reqHeaders = getallheaders();

$acceptHeader   = isset($reqHeaders['Accept']) ? $reqHeaders['Accept'] : "*/*";
$originalAccept = $acceptHeader;

$id                  = isset($_GET['id'])                                       ? (string)$_GET['id']                                       : null;
$version             = isset($_GET['version'])                                  ? (string)$_GET['version']                                  : null;
$contentRepList      = isset($_GET['contentRepresentationPriorityList'])        ? (string)$_GET['contentRepresentationPriorityList']        : null;
$doNotFallback       = isset($_GET['doNotFallbackToBaselineRepresentation'])    ? (string)$_GET['doNotFallbackToBaselineRepresentation']    : null;
$assetResolutionMode = isset($_GET['assetResolutionMode'])                      ? (string)$_GET['assetResolutionMode']                      : null;

// base64 never contains spaces: a space here is a "+" the client left unencoded
if ($contentRepList !== null) $contentRepList = str_replace(' ', '+', $contentRepList);
if ($doNotFallback !== null)  $doNotFallback  = in_array(strtolower($doNotFallback), array('true', '1'), true) ? 'true' : 'false';

// ---------------------------------------------------------------
// Material / DXT detection
// ---------------------------------------------------------------
$materialMap = array(
    "rbx-format/color_dxt" => "color_dxt",
    "rbx-format/spec_dxt"  => "spec_dxt",
    "rbx-format/norm_dxt"  => "norm_dxt",
    "ktx/dxt"              => "ktx_dxt",
);

// Allow ?accept= override when client sends */* (batch.php hands material
// formats over this way). Only material formats: the value is sent upstream.
$acceptQuery = isset($_GET['accept']) ? $_GET['accept'] : null;
if ($acceptQuery !== null && isset($materialMap[$acceptQuery]) && $acceptHeader === '*/*') {
    $acceptHeader = $acceptQuery;
}

$isItMaterial   = isset($materialMap[$acceptHeader]);
$materialSuffix = $isItMaterial ? $materialMap[$acceptHeader] : null;

// ---------------------------------------------------------------
// Helpers
// ---------------------------------------------------------------
function is_gzipped($data) {
    return strlen($data) >= 2 && ord($data[0]) === 0x1f && ord($data[1]) === 0x8b;
}

function safe_gzdecode($data) {
    if (is_gzipped($data)) {
        $decoded = gzdecode($data);
        return ($decoded !== false) ? $decoded : $data;
    }
    return $data;
}

function detectMime($data) {
    if (strlen($data) < 4) return "application/octet-stream";
    // binary rbxm/rbxl also starts with "<roblox" — check it before the XML test
    if (isRobloxBinary($data))                        return "application/octet-stream";
    if (substr($data, 0, 8) === "\x89PNG\r\n\x1a\n") return "image/png";
    if (substr($data, 0, 3) === "\xff\xd8\xff")       return "image/jpeg";
    if (substr($data, 0, 4) === "GIF8")                return "image/gif";
    if (substr($data, 0, 4) === "OggS")                return "audio/ogg";
    if (substr($data, 0, 3) === "ID3" || substr($data, 0, 2) === "\xff\xfb") return "audio/mpeg";
    if (substr($data, 0, 4) === "RIFF")                return "audio/wav";
    if (strpos($data, "<roblox") !== false)             return "application/xml";
    return "application/octet-stream";
}

function isRobloxBinary($data) {
    return strlen($data) >= 8 && substr($data, 0, 8) === "<roblox!";
}

// A Roblox model document, binary or XML. Models (dynamic heads, accessories,
// packages) have per-representation payloads, so one must never stand in for
// another — e.g. an R6 baseline SpecialMesh head vs the R15 MeshPart head.
function isRobloxModel($data) {
    return isRobloxBinary($data) || strpos(substr($data, 0, 512), "<roblox") !== false;
}

// A query value as it goes into a cache file name. Plain tokens (the base64
// lists and short mode names Roblox sends) keep their name so existing cache
// files still hit; anything else is hashed, so no value can smuggle in a
// path separator or "..".
function cacheToken($value) {
    return preg_match('/^[A-Za-z0-9+=_-]{1,120}$/', $value) ? $value : "h" . md5($value);
}

function buildRedirectUrl($id) {
    $url = "https://assetdelivery.rbolock.tk/v1/asset/?id=" . $id . "&dontRedirect=true";
    foreach ($_GET as $name => $value) {
        if ($name === 'id' || $name === 'dontRedirect') continue;
        $url .= "&" . rawurlencode($name) . "=" . rawurlencode($value);
    }
    return $url;
}

function sendAsset($id, $data) {
    ob_end_clean();
    $etag    = '"' . md5($data) . '"';
    $expires = 60 * 60 * 24 * 365;

    if (isset($_SERVER['HTTP_IF_NONE_MATCH']) && $_SERVER['HTTP_IF_NONE_MATCH'] === $etag) {
        http_response_code(304);
        exit();
    }

    $dontRedirect = isset($_GET['dontRedirect']) ? $_GET['dontRedirect'] : null;
    // same URL, different Accept (materials) = different bytes
    header("Vary: Accept");
    if ($dontRedirect === 'true') {
        http_response_code(200);
        header("Accept-Ranges: bytes");
        header("Content-Type: " . detectMime($data));
        header("Content-Length: " . strlen($data));
        header("Cache-Control: public, max-age=" . $expires);
        header("Expires: " . gmdate("D, d M Y H:i:s", time() + $expires) . " GMT");
        header("ETag: " . $etag);
        header("Last-Modified: " . gmdate("D, d M Y H:i:s", time()) . " GMT");
        echo $data;
        exit();
    }

    http_response_code(302);
    header("Location: " . buildRedirectUrl($id));
    exit();
}

function maybePersistUpdatedCookie($responseHeaders, $cookieFilePath) {
    if ($cookieFilePath === null) return;
    if (!preg_match('/^Set-Cookie:.*?\.ROBLOSECURITY=([^;]+)/im', $responseHeaders, $m)) return;
    $newCookie = trim($m[1]);
    if (strlen($newCookie) < 50) {
        error_log("asset.php: Set-Cookie value looks invalid (too short), ignoring.");
        return;
    }
    $currentCookie = file_exists($cookieFilePath) ? trim(file_get_contents($cookieFilePath)) : '';
    if ($newCookie === $currentCookie) return;
    if (file_put_contents($cookieFilePath, $newCookie) !== false) {
        error_log("asset.php: .ROBLOSECURITY refreshed -> " . basename($cookieFilePath));
    } else {
        error_log("asset.php: Failed to write refreshed cookie to " . $cookieFilePath);
    }
}

// ---------------------------------------------------------------
// DNS-over-HTTPS resolver — bypasses hosts file redirects.
// Caches per-hostname for 10 minutes in system temp dir.
// ---------------------------------------------------------------
function resolveViaDoH($hostname) {
    $cacheFile = sys_get_temp_dir() . '/rblx_dns_' . md5($hostname) . '.txt';
    if (file_exists($cacheFile) && (time() - filemtime($cacheFile)) < 600) {
        $cached = trim(file_get_contents($cacheFile));
        if (filter_var($cached, FILTER_VALIDATE_IP) && $cached !== '127.0.0.1') return $cached;
    }

    // Google DoH
    $doh = @file_get_contents('https://dns.google/resolve?name=' . urlencode($hostname) . '&type=A');
    if ($doh) {
        $json = @json_decode($doh, true);
        if (!empty($json['Answer'])) {
            foreach ($json['Answer'] as $ans) {
                if (isset($ans['data']) && filter_var($ans['data'], FILTER_VALIDATE_IP) && $ans['data'] !== '127.0.0.1') {
                    file_put_contents($cacheFile, $ans['data']);
                    return $ans['data'];
                }
            }
        }
    }

    // Cloudflare DoH fallback
    $doh2 = @file_get_contents(
        'https://cloudflare-dns.com/dns-query?name=' . urlencode($hostname) . '&type=A',
        false,
        stream_context_create(array('http' => array('header' => "Accept: application/dns-json\r\n")))
    );
    if ($doh2) {
        $json2 = @json_decode($doh2, true);
        if (!empty($json2['Answer'])) {
            foreach ($json2['Answer'] as $ans) {
                if (isset($ans['data']) && filter_var($ans['data'], FILTER_VALIDATE_IP) && $ans['data'] !== '127.0.0.1') {
                    file_put_contents($cacheFile, $ans['data']);
                    return $ans['data'];
                }
            }
        }
    }

    return null;
}

// ---------------------------------------------------------------
// Manual redirect follower.
// CURLOPT_FOLLOWLOCATION is disabled — Roblox redirects assets to
// CDN hostnames that may be in the hosts file pointing to 127.0.0.1.
// We resolve each redirect hop via DoH and strip auth cookies on
// CDN hops to avoid sending credentials to third parties.
//
// Returns: string body | '##RATELIMITED##' | '##FORBIDDEN##' | false
// ---------------------------------------------------------------
function fetchWithRedirects($url, $extraHeaders = array(), $maxRedirects = 5, $cookieFilePath = null) {
    $headers = array_merge(array(
        "User-Agent: Roblox/WinInetRobloxApp/0.726.0.7261140 (GlobalDist; RobloxDirectDownload)",
        "Accept: */*",
        "Accept-Encoding: gzip",
        "Cache-Control: no-cache",
        "Connection: keep-alive",
    ), $extraHeaders);

    for ($hop = 0; $hop < $maxRedirects; $hop++) {
        $parsed   = parse_url($url);
        $hostname = isset($parsed['host']) ? $parsed['host'] : '';
        $port     = isset($parsed['port']) ? (int)$parsed['port']
                  : (isset($parsed['scheme']) && $parsed['scheme'] === 'https' ? 443 : 80);
        $scheme   = isset($parsed['scheme']) ? $parsed['scheme'] : 'https';

        $resolvedIP = resolveViaDoH($hostname);

        $ch = curl_init();
        curl_setopt($ch, CURLOPT_URL,             $url);
        curl_setopt($ch, CURLOPT_HTTPHEADER,      $headers);
        curl_setopt($ch, CURLOPT_HEADER,          1);
        curl_setopt($ch, CURLOPT_RETURNTRANSFER,  true);
        curl_setopt($ch, CURLOPT_FOLLOWLOCATION,  false);
        curl_setopt($ch, CURLOPT_CONNECTTIMEOUT,  10);
        curl_setopt($ch, CURLOPT_TIMEOUT,         60);
        curl_setopt($ch, CURLOPT_SSL_VERIFYHOST,  0);
        curl_setopt($ch, CURLOPT_SSL_VERIFYPEER,  0);
        curl_setopt($ch, CURLOPT_LOW_SPEED_LIMIT, 200);
        curl_setopt($ch, CURLOPT_LOW_SPEED_TIME,  15);
        if ($resolvedIP) {
            curl_setopt($ch, CURLOPT_RESOLVE, array($hostname . ":" . $port . ":" . $resolvedIP));
        }

        $response   = curl_exec($ch);
        $httpCode   = curl_getinfo($ch, CURLINFO_HTTP_CODE);
        $headerSize = curl_getinfo($ch, CURLINFO_HEADER_SIZE);
        $curlError  = curl_error($ch);
        curl_close($ch);

        if ($response === false || !empty($curlError)) {
            error_log("asset.php: curl error hop $hop for $url — $curlError");
            return false;
        }

        $responseHeaders = substr($response, 0, $headerSize);
        $body            = substr($response, $headerSize);

        // Only persist cookie on hop 0 (authenticated Roblox request)
        if ($hop === 0) {
            maybePersistUpdatedCookie($responseHeaders, $cookieFilePath);
        }

        if ($httpCode >= 200 && $httpCode < 300) {
            return $body;
        }

        if ($httpCode >= 300 && $httpCode < 400) {
            if (preg_match('/^Location:\s*(.+)$/im', $responseHeaders, $m)) {
                $location = trim($m[1]);
                if (substr($location, 0, 4) !== 'http') {
                    $location = $scheme . '://' . $hostname . '/' . ltrim($location, '/');
                }
                $url = $location;
                // Strip auth cookies on CDN hops
                $headers = array_values(array_filter($headers, function($h) {
                    return stripos($h, 'Cookie:') === false;
                }));
                continue;
            }
            return false;
        }

        if ($httpCode === 429) return '##RATELIMITED##';
        if ($httpCode === 403) {
            error_log("asset.php: HTTP 403 hop $hop for $url — asset is private or moderated");
            return '##FORBIDDEN##';
        }

        error_log("asset.php: HTTP $httpCode hop $hop for $url");
        return false;
    }

    error_log("asset.php: too many redirects for $url");
    return false;
}

// ---------------------------------------------------------------
// XML envelope unwrap.
// Some assets come back as an XML wrapper pointing to the real
// asset URL (materials). Extract the inner URL and fetch it,
// resolving via DoH so CDN hops work correctly.
//
// Models are XML too, and their <url>s are the MeshId/TextureId
// of the parts inside. Unwrapping one used to hand the client a
// bare mesh in place of a hat, head or package, so any document
// that carries geometry or an avatar item is served untouched.
// ---------------------------------------------------------------
function unwrapXmlIfNeeded($data, $ROBLOSECURITYDATA, $cookieFilePath) {
    if (strpos($data, "<roblox") === false && strpos($data, "<?xml") === false) {
        return $data;
    }

    libxml_use_internal_errors(true);
    $xml = @simplexml_load_string($data);
    if ($xml === false) return $data;

    $modelClasses = array(
        "Accessory", "Accoutrement", "Hat", "Tool", "Model", "Folder",
        "Part", "MeshPart", "UnionOperation", "SpecialMesh", "CharacterMesh",
    );
    $classes = $xml->xpath('//Item/@class');
    foreach ((is_array($classes) ? $classes : array()) as $class) {
        if (in_array((string)$class, $modelClasses, true)) return $data;
    }

    $urls = $xml->xpath('//url');

    if (!empty($urls)) {
        $innerUrl = (string)$urls[0];
        // Always route through assetdelivery.roblox.com regardless of what the XML says
        $innerUrl = preg_replace('#https?://[^/]+#', 'https://assetdelivery.roblox.com', $innerUrl);

        $innerRaw = fetchWithRedirects(
            $innerUrl,
            array(
                "Cookie: .ROBLOSECURITY=" . $ROBLOSECURITYDATA,
                "Roblox-Place-Id: 0"
            ),
            5,
            $cookieFilePath
        );

        if ($innerRaw !== false && $innerRaw !== '##RATELIMITED##' && $innerRaw !== '##FORBIDDEN##' && strlen($innerRaw) > 0) {
            return safe_gzdecode($innerRaw);
        }
    }

    return $data;
}

// ---------------------------------------------------------------
// Build the Roblox fetch URL with all relevant query params
// ---------------------------------------------------------------
function buildRobloxUrl($id, $version, $contentRepList, $doNotFallback, $assetResolutionMode) {
    $url = "https://assetdelivery.roblox.com/v1/asset/?id=" . $id;
    if ($version !== null)             $url .= "&version=" . $version;
    if ($contentRepList !== null)      $url .= "&contentRepresentationPriorityList=" . rawurlencode($contentRepList);
    if ($doNotFallback !== null)       $url .= "&doNotFallbackToBaselineRepresentation=" . $doNotFallback;
    if ($assetResolutionMode !== null) $url .= "&assetResolutionMode=" . rawurlencode($assetResolutionMode);
    return $url;
}

// ---------------------------------------------------------------
// Fetch from Roblox with retry + secondary cookie fallback
// ---------------------------------------------------------------
function fetchFromRoblox($id, $version, $contentRepList, $doNotFallback, $assetResolutionMode,
                          $acceptHeader, $placeIdToImpersonate,
                          $ROBLOSECURITYDATA, $cookiePath,
                          $ROBLOSECURITYDATA2, $cookiePath2,
                          $maxRetries = 3) {

    $url = buildRobloxUrl($id, $version, $contentRepList, $doNotFallback, $assetResolutionMode);

    $extraHeaders = array(
        "Accept: " . $acceptHeader,
        "Cookie: .ROBLOSECURITY=" . $ROBLOSECURITYDATA,
        "Roblox-Place-Id: " . $placeIdToImpersonate,
        "PlayerCount: 15",
        "Content-Type: application/json; charset=utf-8",
    );

    for ($attempt = 1; $attempt <= $maxRetries; $attempt++) {
        $raw = fetchWithRedirects($url, $extraHeaders, 5, $cookiePath);

        if ($raw === '##FORBIDDEN##') return '##FORBIDDEN##';

        // Primary failed or rate-limited — try secondary cookie immediately
        if ($raw === '##RATELIMITED##' || $raw === false) {
            if (!empty($ROBLOSECURITYDATA2)) {
                $reason = ($raw === '##RATELIMITED##') ? 'rate-limited' : 'failed';
                error_log("asset.php: primary $reason for id=$id on attempt $attempt, trying secondary cookie");
                $extraHeaders2 = array(
                    "Accept: " . $acceptHeader,
                    "Cookie: .ROBLOSECURITY=" . $ROBLOSECURITYDATA2,
                    "Roblox-Place-Id: " . $placeIdToImpersonate,
                    "PlayerCount: 15",
                    "Content-Type: application/json; charset=utf-8",
                );
                $raw2 = fetchWithRedirects($url, $extraHeaders2, 5, $cookiePath2);
                if ($raw2 === '##FORBIDDEN##') return '##FORBIDDEN##';
                if ($raw2 !== false && $raw2 !== '##RATELIMITED##') return safe_gzdecode($raw2);
                error_log("asset.php: secondary also failed for id=$id on attempt $attempt");
            }
            continue;
        }

        if ($raw !== false) {
            $decoded = safe_gzdecode($raw);
            if (strlen($decoded) > 0) return $decoded;
        }

        error_log("asset.php: fetch attempt $attempt failed for id=$id, retrying...");
    }

    return false;
}

// ---------------------------------------------------------------
// Determine cache file path based on request params.
// Every param that changes what Roblox returns is part of the key,
// so two representations of one asset never share a file. The
// single-param names are unchanged, so existing cache files still hit.
// ---------------------------------------------------------------
function getCachePath($cacheDir, $id, $isItMaterial, $materialSuffix, $version, $contentRepList, $doNotFallback, $assetResolutionMode) {
    $path = $cacheDir . $id;
    if ($isItMaterial && $materialSuffix !== null) $path .= "-" . $materialSuffix;
    if ($version !== null)                         $path .= "-ver" . $version;
    if ($contentRepList !== null)                  $path .= "-BASE64_" . cacheToken($contentRepList);
    if ($doNotFallback === 'true')                 $path .= "-NoFallback";
    if ($assetResolutionMode !== null)             $path .= "-AssetRes_" . cacheToken($assetResolutionMode);
    return $path;
}

// ---------------------------------------------------------------
// Validate ID
// ---------------------------------------------------------------
if (empty($id) || !preg_match('/^[1-9][0-9]*$/', $id)
    || ($version !== null && !preg_match('/^[0-9]{1,10}$/', $version))) {
    ob_end_clean();
    header("Content-Type: application/json");
    http_response_code(400);
    die('{"errors":[{"code":400,"message":"Bad Request"}]}');
}

// ---------------------------------------------------------------
// 1. Local asset override folders (checked before cache)
// ---------------------------------------------------------------
foreach (array(
    $docRoot . "/AssetReplacements/" . $id,
    $docRoot . "/CustomAssets/"      . $id,
    $docRoot . "/Asset/tempassets/"  . $id,
    $docRoot . "/Assets/"            . $id,
) as $localPath) {
    if (file_exists($localPath) && filesize($localPath) > 0) {
        sendAsset($id, file_get_contents($localPath));
    }
}

// ---------------------------------------------------------------
// 2. Cache lookup
// ---------------------------------------------------------------
if (!is_dir($cacheDir)) {
    mkdir($cacheDir, 0755, true);
}

$cachePath      = getCachePath($cacheDir, $id, $isItMaterial, $materialSuffix, $version, $contentRepList, $doNotFallback, $assetResolutionMode);
$plainCachePath = $cacheDir . $id;

if (file_exists($cachePath) && filesize($cachePath) > 0) {
    sendAsset($id, file_get_contents($cachePath));
}

// ---------------------------------------------------------------
// 2a. Existing-cache compatibility for BASE64/material assets
//
// The older working cache used these filenames directly:
//     <id>-BASE64_<contentRepresentationPriorityList>
//     <id>-<material suffix>
//
// The migrated cache key can contain multiple request dimensions at
// once. Keep that new key for all new writes (important for R6/R15
// separation), but recognize the already-existing cache files so
// materials/terrain do not need to be downloaded again.
//
// IMPORTANT: compatibility lookup never falls back to the plain
// <id> file. A plain model/avatar representation must not satisfy a
// representation-specific request.
// ---------------------------------------------------------------

// Old BASE64 cache naming used the raw representation token.
// cacheToken() deliberately preserves normal Roblox BASE64 tokens,
// so this is normally the exact filename already on disk.
if ($contentRepList !== null) {
    $legacyBase64Path = $cacheDir . $id . "-BASE64_" . cacheToken($contentRepList);

    if ($legacyBase64Path !== $cachePath
        && file_exists($legacyBase64Path)
        && filesize($legacyBase64Path) > 0) {
        sendAsset($id, file_get_contents($legacyBase64Path));
    }
}

// Older material requests used only the material suffix in the
// filename, even when other optional request parameters were present.
if ($isItMaterial && $materialSuffix !== null) {
    $legacyMaterialPath = $cacheDir . $id . "-" . $materialSuffix;

    if ($legacyMaterialPath !== $cachePath
        && file_exists($legacyMaterialPath)
        && filesize($legacyMaterialPath) > 0) {
        sendAsset($id, file_get_contents($legacyMaterialPath));
    }
}

// Fall back to plain cache only for truly generic requests
// (no version, no material, no BASE64 variant, no AssetRes variant)
if ($cachePath !== $plainCachePath && empty($version) && !$isItMaterial && $contentRepList === null && $assetResolutionMode === null) {
    if (file_exists($plainCachePath) && filesize($plainCachePath) > 0) {
        sendAsset($id, file_get_contents($plainCachePath));
    }
}

// ---------------------------------------------------------------
// 2b. Plain-file → BASE64 variant generation
//
// When the client requests a contentRepresentationPriorityList
// variant (e.g. a specific KTX2 quality tier) and that BASE64
// variant file does not exist in cache, but the plain file DOES
// exist (e.g. a PNG you dropped in as just "500"), we copy the
// plain file to the BASE64 variant cache path and serve it.
//
// This makes manually placed assets (.png, .mesh, etc.) work
// automatically for all quality tiers Roblox might request,
// without needing to pre-generate every variant by hand.
//
// Audio files (.ogg, .mp3, .wav) are skipped — they are never
// requested with contentRepresentationPriorityList by Roblox.
//
// KTX2 and FMD files are also skipped — these are already-
// transcoded Roblox formats. Serving them as a different quality
// tier would cause all tiers to show the same (lowest) quality,
// ignoring render distance.
//
// Roblox model documents are skipped too: a model's variants are
// different payloads, not quality tiers (a dynamic head's plain
// copy is the R6 SpecialMesh head, its AssetRes_MPHA variant the
// R15 MeshPart head), so each one comes from Roblox.
// ---------------------------------------------------------------
if ($contentRepList !== null && $cachePath !== $plainCachePath) {
    if (file_exists($plainCachePath) && filesize($plainCachePath) > 0) {
        $plainData = file_get_contents($plainCachePath);
        $mime      = detectMime($plainData);

        // KTX2 magic: \xABKTX 20\xBB  (already a transcoded texture)
        $isKTX2 = (strlen($plainData) >= 7 && substr($plainData, 0, 7) === "\xabKTX 20");
        // FMD magic: starts with "fmd"  (already a transcoded mesh)
        $isFMD  = (strlen($plainData) >= 3 && substr($plainData, 0, 3) === "fmd");

        // Only generate variant for raw formats (PNG, JPEG, mesh, etc.)
        // Skip audio, KTX2, FMD and models (see above)
        if (strpos($mime, 'audio/') === false && !$isKTX2 && !$isFMD && !isRobloxModel($plainData)) {
            file_put_contents($cachePath, $plainData);
            error_log("asset.php: generated BASE64 variant for id=$id contentRep=$contentRepList from plain cache");
            sendAsset($id, $plainData);
        }
    }
}

// ---------------------------------------------------------------
// 2c. Plain-file → AssetRes variant generation
//
// mirrors step 2b exactly but for assetResolutionMode requests.
// When Roblox requests a specific resolution variant (-AssetRes_X)
// and it doesn't exist in cache, but the plain file does (e.g. a
// mesh or png you dropped in manually), copy it over and serve it.
//
// Same guards as 2b apply:
//   - Skip audio  (never uses AssetRes)
//   - Skip KTX2   (already-transcoded texture, let Roblox serve it)
//   - Skip FMD    (already-transcoded mesh, let Roblox serve it)
//   - Skip models (each variant is its own payload, let Roblox serve it)
// ---------------------------------------------------------------
if ($assetResolutionMode !== null && $cachePath !== $plainCachePath) {
    if (file_exists($plainCachePath) && filesize($plainCachePath) > 0) {
        $plainData = file_get_contents($plainCachePath);
        $mime      = detectMime($plainData);

        $isKTX2 = (strlen($plainData) >= 7 && substr($plainData, 0, 7) === "\xabKTX 20");
        $isFMD  = (strlen($plainData) >= 3 && substr($plainData, 0, 3) === "fmd");

        if (strpos($mime, 'audio/') === false && !$isKTX2 && !$isFMD && !isRobloxModel($plainData)) {
            file_put_contents($cachePath, $plainData);
            error_log("asset.php: generated AssetRes variant for id=$id assetResolutionMode=$assetResolutionMode from plain cache");
            sendAsset($id, $plainData);
        }
    }
}

// ---------------------------------------------------------------
// 3. Fetch from Roblox
// ---------------------------------------------------------------
if (empty($ROBLOSECURITYDATA)) {
    ob_end_clean();
    error_log("asset.php: Missing primary ROBLOSECURITY cookie.");
    http_response_code(500);
    die('{"errors":[{"code":500,"message":"Server configuration error."}]}');
}

$TheAssetData = fetchFromRoblox(
    $id, $version, $contentRepList, $doNotFallback, $assetResolutionMode,
    $acceptHeader, $placeIdToImpersonate,
    $ROBLOSECURITYDATA, $cookiePath,
    $ROBLOSECURITYDATA2, $cookiePath2
);

if ($TheAssetData === '##FORBIDDEN##') {
    ob_end_clean();
    error_log("asset.php: asset id=$id is private or moderated (403).");
    http_response_code(403);
    die('{"errors":[{"code":1,"message":"User is not authorized to access Asset."}]}');
}

if ($TheAssetData === false || strlen($TheAssetData) === 0) {
    ob_end_clean();
    error_log("asset.php: failed to fetch asset id=$id after retries.");
    http_response_code(502);
    die('{"errors":[{"code":0,"message":"Could not fetch asset from Roblox."}]}');
}

// ---------------------------------------------------------------
// 4. XML unwrap (materials, avatar assets, etc.)
// ---------------------------------------------------------------
$TheAssetData = unwrapXmlIfNeeded($TheAssetData, $ROBLOSECURITYDATA, $cookiePath);

// ---------------------------------------------------------------
// 5. Cache and serve
// Save exactly the variant that was requested. The plain file is
// only ever written by a plain request: copying a variant into it
// made every later plain request get that variant — an R15 MeshPart
// dynamic head served to R6, KTX2/FMD served where PNG/mesh is expected.
// ---------------------------------------------------------------
file_put_contents($cachePath, $TheAssetData);

sendAsset($id, $TheAssetData);
?>
