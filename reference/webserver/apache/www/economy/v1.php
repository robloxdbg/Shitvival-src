<?php
header('Content-Type: application/json');

// The local experience uses place id 1. Keep its public-facing metadata here
// as the authoritative value; unlike ordinary assets, it must never be
// replaced by a Roblox response or an old cache entry.
define('LOCAL_PLACE_ID', '1');
function localPlaceDetailsJson($assetId) {
    $json = '{"TargetId":0,"ProductType":null,"AssetId":5698907818,"ProductId":0,"Name":"RBLXHUB Forever","Description":"Set in November 2055, Re:Infected is an infection-based zombie game where you fight against rapidly evolving, powerful zombies—both \\"normal\\" and supernatural—or fall into the ranks of their ever-growing cult for \\"paradise\\".\\n\\nSTATS HERE WILL NOT CARRY OVER TO THE FINAL RELEASE\\nAlso, many badges are currently unavailable.\\n\\nTitle Meaning: Reincarnation of the Infected\\nPreviously known as Zombie Forces Legacy\\n\\nThis is inspired by Zombie Forces that was made by LeZacky and various other games such as Counter Strike: Online in its zombies mode.","AssetTypeId":9,"Creator":{"Id":28063804,"Name":"Kanye","CreatorType":"User","CreatorTargetId":28063804,"HasVerifiedBadge":true},"IconImageAssetId":85530257967981,"Created":"2020-09-16T17:01:17.483Z","Updated":"2026-09-19T17:34:04.7580566Z","PriceInRobux":null,"PriceInTickets":null,"Sales":0,"IsNew":false,"IsForSale":false,"IsPublicDomain":false,"IsLimited":false,"IsLimitedUnique":false,"Remaining":null,"MinimumMembershipLevel":0,"ContentRatingTypeId":0,"SaleAvailabilityLocations":null,"SaleLocation":null,"CollectibleItemId":null,"CollectibleProductId":null,"CollectiblesItemDetails":null,"TimedOptions":null}';
    return str_replace('"AssetId":5698907818', '"AssetId":' . $assetId, $json);
}

// /v2/assets/{id}/details — proxy Roblox once, then serve the cached response.
$requestPath = parse_url(isset($_SERVER['REQUEST_URI']) ? $_SERVER['REQUEST_URI'] : '', PHP_URL_PATH);
if (is_string($requestPath) && preg_match('#^/v2/assets/([0-9]+)/details/?$#i', $requestPath, $matches)) {
    $assetId = $matches[1];

    if ($assetId === LOCAL_PLACE_ID) {
        http_response_code(200);
        header('Cache-Control: no-store');
        die(localPlaceDetailsJson($assetId));
    }

    $cacheDir = __DIR__ . '/cache/assets';
    $cachePath = $cacheDir . '/' . $assetId . '.json';

    if (is_file($cachePath) && filesize($cachePath) > 0) {
        http_response_code(200);
        header('Cache-Control: public, max-age=86400');
        die(file_get_contents($cachePath));
    }

    $upstreamUrl = 'https://economy.roblox.com/v2/assets/' . $assetId . '/details';
    $curl = curl_init($upstreamUrl);
    curl_setopt_array($curl, array(
        CURLOPT_RETURNTRANSFER => true,
        CURLOPT_FOLLOWLOCATION => true,
        CURLOPT_CONNECTTIMEOUT => 10,
        CURLOPT_TIMEOUT => 30,
        CURLOPT_SSL_VERIFYHOST => 0,
        CURLOPT_SSL_VERIFYPEER => false,
        CURLOPT_HTTPHEADER => array('Accept: application/json'),
        CURLOPT_USERAGENT => 'Roblox/WinInetRobloxApp',
    ));
    $responseBody = curl_exec($curl);
    $responseCode = (int)curl_getinfo($curl, CURLINFO_HTTP_CODE);
    curl_close($curl);

    if ($responseBody === false || $responseCode === 0) {
        http_response_code(502);
        die('{"errors":[{"code":0,"message":"Could not fetch asset details from Roblox."}]}');
    }

    if ($responseCode === 404) {
        $responseBody = localPlaceDetailsJson($assetId);
        if (!is_dir($cacheDir)) {
            mkdir($cacheDir, 0755, true);
        }
        file_put_contents($cachePath, $responseBody, LOCK_EX);
        http_response_code(200);
        header('Cache-Control: public, max-age=86400');
        die($responseBody);
    }

    if ($responseCode < 200 || $responseCode >= 300 || trim($responseBody) === '') {
        http_response_code($responseCode);
        die($responseBody);
    }

    if (!is_dir($cacheDir)) {
        mkdir($cacheDir, 0755, true);
    }
    file_put_contents($cachePath, $responseBody, LOCK_EX);

    http_response_code(200);
    header('Cache-Control: public, max-age=86400');
    die($responseBody);
}

// /v1/users/<userId>/currency — local revival balance.
// Keep this configurable and use a large integer to emulate unlimited Robux
// for local purchase prompts without changing product prices.
$currencyConfigPath = __DIR__ . '/currency.json';
$currencyConfig = array('robux' => 2147483647);
if (is_file($currencyConfigPath)) {
    $configuredCurrency = json_decode(file_get_contents($currencyConfigPath), true);
    if (is_array($configuredCurrency) && isset($configuredCurrency['robux'])
        && is_numeric($configuredCurrency['robux'])) {
        $currencyConfig['robux'] = (int)$configuredCurrency['robux'];
    }
}

http_response_code(200);
die(json_encode(array('robux' => $currencyConfig['robux'])));
