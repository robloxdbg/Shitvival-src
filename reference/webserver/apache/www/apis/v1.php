<?php
date_default_timezone_set('UTC');
header('Content-Type: application/json');

$uri = strtok($_SERVER['REQUEST_URI'], '?');
$uri = '/' . ltrim($uri, '/');

// ServerSocialScript consumes the reciprocal-block response as `result.users`.
// Return an empty users array for the no-blocks case so its startup coroutine
// can complete without attempting to iterate a missing field.
if ($uri === '/user-blocking-api/v1/users/rcc/batch-check-reciprocal-block'
    || $uri === '/user-blocking-api/v1/users/batch-check-reciprocal-block') {
    http_response_code(200);
    die(json_encode(array('users' => array())));
}

// Marketplace responses must not be served from an earlier empty/error
// response cached by the client or an intermediary.
if (strpos($uri, '/developer-products/') === 0
    || strpos($uri, '/game-passes/') === 0
    || strpos($uri, '/game-transactions/') === 0
    || strpos($uri, '/v2/developer-products/') === 0) {
    header('Cache-Control: no-store, no-cache, must-revalidate, max-age=0');
    header('Pragma: no-cache');
    header('Expires: 0');
}

// The 0.735 server polls this legacy path on apis.roblox.com. That host
// rewrites every request into this file, so bridge it to the shared handler.
if (preg_match('#^/gametransactions/getpendingtransactions/[^/]+/?$#', $uri)) {
    require dirname(__FILE__) . '/../v1/gametransactions.php';
    exit;
}

// MarketplaceService asks the APIs host for the local user's Robux balance
// before showing the developer-product prompt. Keep this in the same host
// router as the purchase endpoint, while sourcing the configured balance from
// the shared economy JSON file.
if ($uri === '/v1/user/currency') {
    $currencyPath = dirname(__FILE__) . '/../economy/currency.json';
    $currency = array('robux' => 2147483647);
    if (is_file($currencyPath)) {
        $configuredCurrency = json_decode(file_get_contents($currencyPath), true);
        if (is_array($configuredCurrency) && isset($configuredCurrency['robux'])
            && is_numeric($configuredCurrency['robux'])) {
            $currency['robux'] = (int)$configuredCurrency['robux'];
        }
    }
    http_response_code(200);
    die(json_encode($currency));
}

// Roblox Messaging Service publish endpoints. A successful publish returns
// HTTP 200 with an empty body.
if (preg_match('#^/cloud/v2/universes/[^/]+:publishMessage$#', $uri)
    || preg_match('#^/messaging-service/v1/universes/[^/]+/topics/[^/]+$#', $uri)) {
    http_response_code(200);
    die();
}

// /asset-permissions-api/v1/assets/check-permissions
// The revival does not model Roblox asset permissions, so allow each
// requested asset while preserving the API's batch response shape.
if ($uri === '/asset-permissions-api/v1/assets/check-permissions') {
    $requestBody = json_decode(file_get_contents('php://input'), true);
    $requests = is_array(isset($requestBody['requests']) ? $requestBody['requests'] : null)
        ? $requestBody['requests']
        : [];

    $results = [];
    foreach ($requests as $_request) {
        $results[] = [
            'value' => [
                'status' => 'HasPermission'
            ]
        ];
    }

    http_response_code(200);
    die(json_encode(['results' => $results]));
}

// /event-subscription/v1/subscribe
// Event delivery is not implemented by the revival; acknowledge the
// subscription so clients can continue their startup flow.
if ($uri === '/event-subscription/v1/subscribe') {
    http_response_code(200);
    die('{}');
}

// Inspect & Buy sends the asset ids parsed from the inspected player's
// HumanoidDescription here.  The avatar-fetch cache is already our local
// source of truth, so build the look response from those saved avatars rather
// than making another request to Roblox.
if ($uri === '/look-api/v1/looks/purchase-details') {
    $body = json_decode(file_get_contents('php://input'), true, 512, JSON_BIGINT_AS_STRING);
    $requestedAssets = is_array(isset($body['assets']) ? $body['assets'] : null)
        ? $body['assets']
        : array();

    $savedAssets = array();
    $avatarDirectory = dirname(__FILE__) . '/../v2/avatar/avatars';
    foreach (glob($avatarDirectory . '/*.json') ?: array() as $avatarFile) {
        $avatar = json_decode(file_get_contents($avatarFile), true, 512, JSON_BIGINT_AS_STRING);
        if (!is_array($avatar)) continue;

        $avatarAssets = isset($avatar['assetAndAssetTypeIds']) && is_array($avatar['assetAndAssetTypeIds'])
            ? $avatar['assetAndAssetTypeIds']
            : array();
        foreach ($avatarAssets as $asset) {
            if (!is_array($asset) || !isset($asset['assetId'])) continue;
            $savedAssets[(string)$asset['assetId']] = array(
                'assetType' => isset($asset['assetTypeId']) ? (int)$asset['assetTypeId'] : 0,
                'meta' => isset($asset['meta']) ? $asset['meta'] : null,
                'name' => 'Avatar Item ' . (string)$asset['assetId'],
            );
        }

        $avatarEmotes = isset($avatar['emotes']) && is_array($avatar['emotes'])
            ? $avatar['emotes']
            : array();
        foreach ($avatarEmotes as $emote) {
            if (!is_array($emote) || !isset($emote['assetId'])) continue;
            $savedAssets[(string)$emote['assetId']] = array(
                'assetType' => 61,
                'meta' => null,
                'name' => isset($emote['assetName']) ? (string)$emote['assetName'] : 'Emote',
            );
        }

        $animationTypes = array(
            'climb' => 48,
            'fall' => 50,
            'idle' => 51,
            'jump' => 52,
            'run' => 53,
            'swim' => 54,
            'walk' => 55,
        );
        $avatarAnimations = isset($avatar['animationAssetIds']) && is_array($avatar['animationAssetIds'])
            ? $avatar['animationAssetIds']
            : array();
        foreach ($avatarAnimations as $animationName => $assetId) {
            $savedAssets[(string)$assetId] = array(
                'assetType' => isset($animationTypes[$animationName]) ? $animationTypes[$animationName] : 24,
                'meta' => null,
                'name' => ucfirst((string)$animationName) . ' Animation',
            );
        }
    }

    // Product details are cached by the economy endpoint when an item is
    // opened.  Load those same records up front, and fetch all missing records
    // concurrently so the first render has real names as well.
    $productDetails = array();
    $missingDetails = array();
    $assetDetailsCache = dirname(__FILE__) . '/../economy/cache/assets';
    if (!is_dir($assetDetailsCache)) mkdir($assetDetailsCache, 0755, true);

    foreach ($requestedAssets as $requestedAsset) {
        if (!is_array($requestedAsset) || !isset($requestedAsset['id'])) continue;
        $assetId = (string)$requestedAsset['id'];
        if (!preg_match('/^\d+$/', $assetId) || isset($productDetails[$assetId])) continue;

        $cachePath = $assetDetailsCache . '/' . $assetId . '.json';
        $details = is_file($cachePath)
            ? json_decode(file_get_contents($cachePath), true, 512, JSON_BIGINT_AS_STRING)
            : null;
        if (is_array($details) && isset($details['Name'])) {
            $productDetails[$assetId] = $details;
        } else {
            $missingDetails[$assetId] = $cachePath;
        }
    }

    if (!empty($missingDetails) && function_exists('curl_multi_init')) {
        $multi = curl_multi_init();
        $handles = array();
        foreach ($missingDetails as $assetId => $cachePath) {
            $handle = curl_init('https://economy.roblox.com/v2/assets/' . $assetId . '/details');
            curl_setopt_array($handle, array(
                CURLOPT_RETURNTRANSFER => true,
                CURLOPT_FOLLOWLOCATION => true,
                CURLOPT_CONNECTTIMEOUT => 8,
                CURLOPT_TIMEOUT => 20,
                CURLOPT_SSL_VERIFYHOST => 0,
                CURLOPT_SSL_VERIFYPEER => false,
                CURLOPT_HTTPHEADER => array('Accept: application/json'),
                CURLOPT_USERAGENT => 'Roblox/WinInetRobloxApp',
            ));
            curl_multi_add_handle($multi, $handle);
            $handles[$assetId] = array('handle' => $handle, 'cachePath' => $cachePath);
        }

        do {
            $status = curl_multi_exec($multi, $running);
            if ($running) curl_multi_select($multi, 1.0);
        } while ($running && $status == CURLM_OK);

        foreach ($handles as $assetId => $entry) {
            $handle = $entry['handle'];
            $response = curl_multi_getcontent($handle);
            $responseCode = (int)curl_getinfo($handle, CURLINFO_HTTP_CODE);
            $details = is_string($response)
                ? json_decode($response, true, 512, JSON_BIGINT_AS_STRING)
                : null;
            if ($responseCode >= 200 && $responseCode < 300
                && is_array($details) && isset($details['Name'])) {
                file_put_contents($entry['cachePath'], $response, LOCK_EX);
                $productDetails[$assetId] = $details;
            }
            curl_multi_remove_handle($multi, $handle);
            curl_close($handle);
        }
        curl_multi_close($multi);
    }

    $items = array();
    $seen = array();
    foreach ($requestedAssets as $requestedAsset) {
        if (!is_array($requestedAsset) || !isset($requestedAsset['id'])) continue;
        $assetId = (string)$requestedAsset['id'];
        if (!preg_match('/^\d+$/', $assetId) || isset($seen[$assetId])) continue;
        $seen[$assetId] = true;

        $saved = isset($savedAssets[$assetId]) ? $savedAssets[$assetId] : array(
            'assetType' => 0,
            'meta' => null,
            'name' => 'Avatar Item ' . $assetId,
        );
        $meta = isset($requestedAsset['meta']) ? $requestedAsset['meta'] : $saved['meta'];
        $details = isset($productDetails[$assetId]) ? $productDetails[$assetId] : array();
        $creator = isset($details['Creator']) && is_array($details['Creator'])
            ? $details['Creator']
            : array();
        $isForSale = !empty($details['IsForSale']);
        $itemRestrictions = array();
        if (!empty($details['IsLimited'])) $itemRestrictions[] = 'Limited';
        if (!empty($details['IsLimitedUnique'])) $itemRestrictions[] = 'LimitedUnique';
        if (!empty($details['CollectibleItemId'])) $itemRestrictions[] = 'Collectible';

        $items[] = array(
            // Keep this as a decimal string: the bundled PHP build is 32-bit,
            // while current Roblox asset ids are much larger than PHP_INT_MAX.
            'id' => $assetId,
            'itemType' => 'Asset',
            'name' => isset($details['Name']) ? (string)$details['Name'] : $saved['name'],
            'description' => isset($details['Description']) ? (string)$details['Description'] : '',
            'assetType' => isset($details['AssetTypeId']) ? (int)$details['AssetTypeId'] : $saved['assetType'],
            'productId' => isset($details['ProductId']) ? (string)$details['ProductId'] : '0',
            'creator' => array(
                'id' => isset($creator['Id']) ? (string)$creator['Id'] : '1',
                'name' => isset($creator['Name']) ? (string)$creator['Name'] : 'Roblox',
                'hasVerifiedBadge' => !empty($creator['HasVerifiedBadge']),
            ),
            'priceInRobux' => isset($details['PriceInRobux']) ? $details['PriceInRobux'] : null,
            'isPurchasable' => $isForSale,
            'quantityOwned' => 1,
            'collectibleItemId' => isset($details['CollectibleItemId']) ? $details['CollectibleItemId'] : null,
            'itemRestrictions' => $itemRestrictions,
            'noPriceStatus' => $isForSale ? null : 'OffSale',
            'meta' => $meta,
        );
    }

    http_response_code(200);
    die(json_encode(array(
        'look' => array(
            'items' => $items,
            'totalPrice' => 0,
            'totalValue' => 0,
        ),
    ), JSON_UNESCAPED_SLASHES));
}

// PurchasePrompt.Network.getRobuxUpsellSuggestions calls this before opening
// a purchase prompt.  An empty object is not a valid no-upsell response: the
// CorePackages client reads the suggestions collection and iterates it with
// ipairs, so the collection must be present and be an array.
if ($uri === '/payments-gateway/v1/products/get-upsell-suggestions') {
    http_response_code(200);
    die(json_encode(array(
        'data' => array(),
        'products' => array(),
        'results' => array(),
        'suggestions' => array(),
        'upsellSuggestions' => array(),
        'upsells' => array()
    )));
}

// Marketplace data used by the 0.735 MarketplaceService implementation.
function marketplaceReadJson($file, $default) {
    if (!file_exists($file)) return $default;
    $value = json_decode(file_get_contents($file), true);
    return is_array($value) ? $value : $default;
}

function marketplaceIdList($value) {
    if (!is_array($value)) return array();
    $ids = array();
    foreach ($value as $id) {
        $id = is_scalar($id) ? trim((string)$id) : '';
        if ($id !== '' && preg_match('/^\d+$/', $id)) $ids[] = $id;
    }
    return $ids;
}

function marketplaceIdsFromRequest($body, $query, $key) {
    $ids = array();
    if (is_array($body) && isset($body[$key])) $ids = marketplaceIdList($body[$key]);
    if (!$ids && isset($query[$key])) {
        $raw = is_array($query[$key]) ? $query[$key] : explode(',', (string)$query[$key]);
        $ids = marketplaceIdList($raw);
    }
    return $ids;
}

function marketplaceJson($value) {
    $json = json_encode($value);
    // PHP 5.5 on 32-bit truncates large Roblox ids if they are decoded as
    // integers. Keep configured ids as strings internally, then emit the
    // numeric JSON Roblox's C++ parser expects.
    return preg_replace('/("(?:id|Id|userId|gamePassId|productId|ProductId|assetId|creatorId|universeId|playerId|placeId|IconImageAssetId|DisplayIconImageAssetId|displayIconImageAssetId|iconImageAssetId|displayIcon)"\s*:)"(\d+)"/', '$1$2', $json);
}

$marketplaceRoot = dirname(__FILE__);
$gamePassConfig = marketplaceReadJson($marketplaceRoot . '/gamepasses.json', array());
$developerProductConfig = marketplaceReadJson($marketplaceRoot . '/developer-products.json', array());
$marketplaceCachePath = $marketplaceRoot . '/marketplace-cache.json';
$marketplaceCache = marketplaceReadJson($marketplaceCachePath, array());

// The 0.735 decomp sends GetProductInfo game-pass requests as a POST to
// /game-passes/v1/game-passes:batchGet and requires a root `gamePasses` array.
// Fetch the public Roblox product-info response once per id and keep the raw
// response on disk. The local response can then be served even when Roblox is
// unavailable, while the client still receives the lower-case fields that
// postProcessGamePassInfo reads from each batch item.
function marketplaceFetchJson($url, &$status) {
    $status = 0;
    if (!function_exists('curl_init')) return null;

    $curl = curl_init($url);
    curl_setopt_array($curl, array(
        CURLOPT_RETURNTRANSFER => true,
        CURLOPT_FOLLOWLOCATION => true,
        CURLOPT_CONNECTTIMEOUT => 3,
        CURLOPT_TIMEOUT => 8,
        CURLOPT_SSL_VERIFYHOST => 0,
        CURLOPT_SSL_VERIFYPEER => false,
        CURLOPT_HTTPHEADER => array('Accept: application/json'),
        CURLOPT_USERAGENT => 'Roblox/WinInetRobloxApp/0.735.0'
    ));
    $body = curl_exec($curl);
    $status = (int)curl_getinfo($curl, CURLINFO_HTTP_CODE);
    curl_close($curl);

    if ($body === false || $status < 200 || $status >= 300) return null;
    $decoded = json_decode($body, true, 512, JSON_BIGINT_AS_STRING);
    return is_array($decoded) ? $decoded : null;
}

function marketplaceWriteCache($file, $cache) {
    if (!is_dir(dirname($file))) @mkdir(dirname($file), 0755, true);
    @file_put_contents($file, json_encode($cache, JSON_PRETTY_PRINT), LOCK_EX);
}

function marketplaceGamePassSource($id, $config, &$cache, $cacheFile) {
    $id = (string)$id;
    if (!isset($cache['gamePasses']) || !is_array($cache['gamePasses'])) {
        $cache['gamePasses'] = array();
    }

    $source = isset($cache['gamePasses'][$id]) && is_array($cache['gamePasses'][$id])
        ? $cache['gamePasses'][$id] : array();

    if (!$source) {
        $status = 0;
        $fetched = marketplaceFetchJson(
            'https://apis.roblox.com/game-passes/v1/game-passes/' . rawurlencode($id) . '/product-info',
            $status
        );
        if (is_array($fetched)) {
            $source = $fetched;
            $cache['gamePasses'][$id] = $fetched;
            marketplaceWriteCache($cacheFile, $cache);
        }
    }

    $configured = isset($config['passes'][$id]) && is_array($config['passes'][$id])
        ? $config['passes'][$id] : array();
    return array_merge($source, $configured);
}

function marketplaceGamePassBatchEntry($id, $source) {
    $id = (string)$id;
    $name = array_key_exists('displayName', $source) ? $source['displayName']
        : (array_key_exists('Name', $source) ? $source['Name']
        : (array_key_exists('name', $source) ? $source['name'] : 'Game Pass ' . $id));
    $description = array_key_exists('displayDescription', $source) ? $source['displayDescription']
        : (array_key_exists('Description', $source) ? $source['Description']
        : (array_key_exists('description', $source) ? $source['description'] : ''));
    $icon = array_key_exists('displayIconImageAssetId', $source) ? $source['displayIconImageAssetId']
        : (array_key_exists('DisplayIconImageAssetId', $source) ? $source['DisplayIconImageAssetId']
        : (array_key_exists('IconImageAssetId', $source) ? $source['IconImageAssetId']
        : (array_key_exists('iconImageAssetId', $source) ? $source['iconImageAssetId'] : 0)));
    $productId = array_key_exists('productId', $source) ? $source['productId']
        : (array_key_exists('ProductId', $source) ? $source['ProductId'] : $id);
    $price = array_key_exists('price', $source) ? $source['price']
        : (array_key_exists('PriceInRobux', $source) ? $source['PriceInRobux'] : 0);
    $forSale = array_key_exists('isForSale', $source) ? (bool)$source['isForSale']
        : (array_key_exists('IsForSale', $source) ? (bool)$source['IsForSale'] : false);

    $icon = preg_match('/^\d+$/', (string)$icon) ? (string)$icon : '0';
    if (!is_numeric($productId)) $productId = $id;
    else $productId = (string)$productId;
    if ($price !== null && !is_numeric($price)) $price = 0;
    elseif ($price !== null) $price = (int)$price;

    // Keep the cached Roblox response untouched, but make a locally served
    // non-sale gamepass purchasable for the same one-Robux fallback used by
    // developer products.
    if (!$forSale) {
        $price = 1;
        $forSale = true;
    }

    $creator = array_key_exists('creator', $source) && is_array($source['creator'])
        ? $source['creator']
        : (array_key_exists('Creator', $source) && is_array($source['Creator']) ? $source['Creator'] : array());
    $creatorId = array_key_exists('id', $creator) ? $creator['id']
        : (array_key_exists('Id', $creator) ? $creator['Id']
        : (array_key_exists('CreatorTargetId', $creator) ? $creator['CreatorTargetId'] : '1'));
    $creatorName = array_key_exists('name', $creator) ? $creator['name']
        : (array_key_exists('Name', $creator) ? $creator['Name'] : 'Roblox');
    $creatorType = array_key_exists('type', $creator) ? $creator['type']
        : (array_key_exists('CreatorType', $creator) ? $creator['CreatorType'] : 'User');

    return array_merge($source, array(
        'id' => $id,
        'productId' => $productId,
        'displayName' => (string)$name,
        'displayDescription' => (string)$description,
        'displayIconImageAssetId' => $icon,
        'price' => $price,
        'isForSale' => $forSale,
        'creator' => array(
            'id' => (string)$creatorId,
            'name' => $creatorName === null ? '' : (string)$creatorName,
            'type' => $creatorType === null ? 'User' : (string)$creatorType
        )
    ));
}

function marketplaceDeveloperProductSource($id, $config, &$cache, $cacheFile) {
    $id = (string)$id;
    if (!isset($cache['developerProducts']) || !is_array($cache['developerProducts'])) {
        $cache['developerProducts'] = array();
    }

    $source = isset($cache['developerProducts'][$id]) && is_array($cache['developerProducts'][$id])
        ? $cache['developerProducts'][$id] : array();

    if (!$source) {
        $status = 0;
        $fetched = marketplaceFetchJson(
            'https://apis.roblox.com/developer-products/v1/developer-products/batch?productIds=' . rawurlencode($id),
            $status
        );
        if (is_array($fetched) && isset($fetched['developerProducts'])
            && is_array($fetched['developerProducts'])) {
            foreach ($fetched['developerProducts'] as $product) {
                if (!is_array($product)) continue;
                $productId = array_key_exists('ProductId', $product) ? (string)$product['ProductId'] : '';
                if ($productId === $id || !$source) $source = $product;
                if ($productId !== '') $cache['developerProducts'][$productId] = $product;
            }
            if ($source) {
                $cache['developerProducts'][$id] = $source;
                marketplaceWriteCache($cacheFile, $cache);
            }
        }
    }

    $configured = isset($config['products'][$id]) && is_array($config['products'][$id])
        ? $config['products'][$id] : array();
    return array_merge($source, $configured);
}

function marketplaceDeveloperProductResponse($id, $source) {
    $id = (string)$id;
    $name = array_key_exists('name', $source) ? $source['name']
        : (array_key_exists('Name', $source) ? $source['Name']
        : (array_key_exists('displayName', $source) ? $source['displayName'] : 'Developer Product ' . $id));
    $description = array_key_exists('description', $source) ? $source['description']
        : (array_key_exists('Description', $source) ? $source['Description']
        : (array_key_exists('displayDescription', $source) ? $source['displayDescription'] : ''));
    $price = array_key_exists('PriceInRobux', $source) ? $source['PriceInRobux']
        : (array_key_exists('price', $source) ? $source['price'] : 1);
    $forSale = array_key_exists('IsForSale', $source) ? (bool)$source['IsForSale']
        : (array_key_exists('isForSale', $source) ? (bool)$source['isForSale'] : false);
    $icon = array_key_exists('IconImageAssetId', $source) ? $source['IconImageAssetId']
        : (array_key_exists('DisplayIconImageAssetId', $source) ? $source['DisplayIconImageAssetId']
        : (array_key_exists('displayIcon', $source) ? $source['displayIcon']
        : (array_key_exists('iconImageAssetId', $source) ? $source['iconImageAssetId'] : 0)));

    // Local purchases are intentionally always affordable. Keep the raw
    // Roblox response in marketplace-cache.json, but expose a one-Robux local
    // sale when Roblox reports that the product is not currently for sale.
    if (!$forSale) {
        $price = 1;
        $forSale = true;
    }
    if ($price !== null && !is_numeric($price)) $price = 1;
    elseif ($price !== null) $price = (int)$price;
    $icon = preg_match('/^\d+$/', (string)$icon) ? (string)$icon : '0';

    $creator = array_key_exists('creator', $source) && is_array($source['creator'])
        ? $source['creator']
        : (array_key_exists('Creator', $source) && is_array($source['Creator']) ? $source['Creator'] : array());
    $creatorId = array_key_exists('id', $creator) ? $creator['id']
        : (array_key_exists('Id', $creator) ? $creator['Id'] : '1');
    $creatorName = array_key_exists('name', $creator) ? $creator['name']
        : (array_key_exists('Name', $creator) ? $creator['Name'] : 'Roblox');
    $creatorType = array_key_exists('type', $creator) ? $creator['type']
        : (array_key_exists('CreatorType', $creator) ? $creator['CreatorType'] : 'User');

    return array_merge($source, array(
        'ProductId' => $id,
        'name' => (string)$name,
        'description' => (string)$description,
        'PriceInRobux' => $price,
        'IsForSale' => $forSale,
        'IconImageAssetId' => $icon,
        'DisplayIconImageAssetId' => $icon,
        'displayIconImageAssetId' => $icon,
        'displayIcon' => $icon,
        'iconImageAssetId' => $icon,
        'price' => $price,
        'isForSale' => $forSale,
        'creator' => array(
            'id' => (string)$creatorId,
            'name' => $creatorName === null ? '' : (string)$creatorName,
            'type' => $creatorType === null ? 'User' : (string)$creatorType
        )
    ));
}

// GetProductInfo(DeveloperProduct) and GetProductInfo(GamePass) use these
// single-item URLs in the 0.735 MarketplaceService build.
if (preg_match('#^/developer-products/v1/developer-products/(\d+)/details$#', $uri, $match)
    || preg_match('#^/v2/developer-products/(\d+)/details$#', $uri, $match)) {
    $id = (string)$match[1];
    $source = marketplaceDeveloperProductSource($id, $developerProductConfig, $marketplaceCache, $marketplaceCachePath);
    $product = marketplaceDeveloperProductResponse($id, $source);
    http_response_code(200);
    die(marketplaceJson($product));
}

if (preg_match('#^/game-passes/v1/game-passes/(\d+)/product-info$#', $uri, $match)) {
    $id = (string)$match[1];
    $source = marketplaceGamePassSource($id, $gamePassConfig, $marketplaceCache, $marketplaceCachePath);
    if (isset($source['TargetId']) || isset($source['ProductType'])) {
        $sourceForSale = array_key_exists('IsForSale', $source) ? (bool)$source['IsForSale']
            : (array_key_exists('isForSale', $source) ? (bool)$source['isForSale'] : false);
        if (!$sourceForSale) {
            $source['PriceInRobux'] = 1;
            $source['IsForSale'] = true;
        }
        http_response_code(200);
        die(marketplaceJson($source));
    }
    $metadata = isset($gamePassConfig['passes'][$id]) && is_array($gamePassConfig['passes'][$id])
        ? $gamePassConfig['passes'][$id] : array();
    $pass = array_merge(array(
        'id' => $id,
        'name' => 'Game Pass ' . $id,
        'description' => '',
        'price' => 1,
        'isForSale' => true,
        'iconImageAssetId' => 0,
        'creator' => array('id' => '1', 'name' => 'Roblox', 'type' => 'User')
    ), $metadata, array('id' => $id));
    if (!isset($pass['isForSale']) || !$pass['isForSale']) {
        $pass['price'] = 1;
        $pass['isForSale'] = true;
    }
    http_response_code(200);
    die(marketplaceJson($pass));
}

// UserOwnsGamePassAsync / GamePassPrefetchOperation.
if ($uri === '/game-passes/v1/game-passes:batchGetOwnership') {
    http_response_code(200);
    die('{"ownershipIdentifiers":[]}');
}

// Batch game-pass metadata. The client accepts the same gamePasses wrapper
// for this endpoint as it does for the universe prefetch response.
if ($uri === '/game-passes/v1/game-passes:batchGet') {
    $body = json_decode(file_get_contents('php://input'), true, 512, JSON_BIGINT_AS_STRING);
    $ids = marketplaceIdsFromRequest($body, $_GET, 'gamePassIds');
    $passes = array();
    foreach ($ids as $id) {
        $entry = marketplaceGamePassSource($id, $gamePassConfig, $marketplaceCache, $marketplaceCachePath);
        $passes[] = marketplaceGamePassBatchEntry($id, $entry);
    }
    http_response_code(200);
    die(marketplaceJson(array('gamePasses' => $passes)));
}

// GamePassPrefetchOperation uses this paged endpoint during game join.
if (preg_match('#^/game-passes/v1/universes/\d+/game-passes$#', $uri)) {
    $metadata = isset($gamePassConfig['passes']) && is_array($gamePassConfig['passes'])
        ? $gamePassConfig['passes'] : array();
    if (isset($marketplaceCache['gamePasses']) && is_array($marketplaceCache['gamePasses'])) {
        $metadata = array_merge($marketplaceCache['gamePasses'], $metadata);
    }
    $passes = array();
    foreach ($metadata as $id => $entry) {
        if (!preg_match('/^\d+$/', (string)$id)) continue;
        $passId = (string)$id;
        $entry = marketplaceGamePassSource($passId, $gamePassConfig, $marketplaceCache, $marketplaceCachePath);
        $passes[] = array_merge(marketplaceGamePassBatchEntry($passId, $entry), array('isOwned' => false));
    }
    http_response_code(200);
    die(marketplaceJson(array('gamePasses' => $passes, 'nextPageToken' => null)));
}

// GetProductInfo(DeveloperProduct) uses this batch endpoint in 0.735.
if ($uri === '/developer-products/v1/developer-products/batch'
    || preg_match('#^/developer-products/v2/universes/\d+/developerproducts$#', $uri)) {
    $ids = marketplaceIdsFromRequest(array(), $_GET, 'productIds');
    $products = array();
    foreach ($ids as $id) {
        $entry = marketplaceDeveloperProductSource($id, $developerProductConfig, $marketplaceCache, $marketplaceCachePath);
        $products[] = marketplaceDeveloperProductResponse($id, $entry);
    }
    http_response_code(200);
    die(marketplaceJson(array('developerProducts' => $products)));
}

if (preg_match('#^/developer-products/v1/universes/\d+/price-levels$#', $uri)) {
    http_response_code(200);
    die('{"priceLevels":[]}');
}

// Developer-product receipts are polled by the server-side MarketplaceService
// after a successful purchase. Keep them on disk until the engine acknowledges
// the receipt, so ProcessReceipt can receive the transaction asynchronously.
$receiptPath = $marketplaceRoot . '/pending-receipts.json';
function marketplaceReceiptsRead($file) {
    if (!is_file($file)) return array();
    $value = json_decode(file_get_contents($file), true);
    return is_array($value) ? $value : array();
}
function marketplaceReceiptsWrite($file, $receipts) {
    @file_put_contents($file, json_encode(array_values($receipts), JSON_PRETTY_PRINT), LOCK_EX);
}

if ($uri === '/developer-products/v1/game-transactions'
    || $uri === '/game-transactions/v1/receipts'
    || $uri === '/game-transactions/v1/receipts:batchGet') {
    $receipts = marketplaceReceiptsRead($receiptPath);
    $polledPlayerId = isset($_GET['playerId']) ? (string)$_GET['playerId'] : '';
    $polledPlaceId = isset($_GET['placeId']) ? (string)$_GET['placeId'] : '';
    $transactions = array();
    foreach ($receipts as $receipt) {
        if (!is_array($receipt)) continue;
        $storedPlayerId = isset($receipt['playerId']) ? (string)$receipt['playerId'] : '';
        if ($polledPlayerId === '' || $storedPlayerId !== $polledPlayerId) continue;
        if ($polledPlaceId !== '' && isset($receipt['placeId']) && (string)$receipt['placeId'] !== '0'
            && (string)$receipt['placeId'] !== $polledPlaceId) continue;
        $productId = isset($receipt['productId']) ? (string)$receipt['productId'] : '0';
        $currencySpent = isset($receipt['currencySpent']) ? (string)(int)$receipt['currencySpent'] : '1';
        $receipt['receiptType'] = 'DeveloperProduct';
        $receipt['action'] = '';
        $receipt['actionArgs'] = array(
            array('Key' => 'productId', 'Value' => $productId),
            array('Key' => 'currencyTypeId', 'Value' => '1'),
            array('Key' => 'unitPrice', 'Value' => $currencySpent)
        );
        $transactions[] = $receipt;
    }
    http_response_code(200);
    // 0.735 parses the response body itself as a root JSON vector and
    // passes each element directly to buildReceiptInfoFromJson().
    die(marketplaceJson($transactions));
}

// Validation acknowledges a ticket; only setComplete consumes a receipt.
if (preg_match('#^/(?:developer-products/v1/game-transactions|game-transactions/v1/receipts)/([^/]+)/validate$#', $uri, $match)) {
    $receiptId = urldecode($match[1]);
    foreach (marketplaceReceiptsRead($receiptPath) as $receipt) {
        if (is_array($receipt) && isset($receipt['receipt']) && (string)$receipt['receipt'] === $receiptId) {
            http_response_code(200);
            die(marketplaceJson(array(
                'playerId' => (string)$receipt['playerId'],
                'productId' => (string)$receipt['productId'],
                'placeId' => (string)$receipt['placeId'],
                'receipt' => $receiptId
            )));
        }
    }
    http_response_code(404);
    die('{"errors":[{"code":1,"message":"Receipt not found"}]}');
}

if (preg_match('#^/developer-products/v1/game-transactions/([^/]+)/setComplete$#', $uri, $match)
    || preg_match('#^/game-transactions/v1/receipts/([^/]+)/setComplete$#', $uri, $match)) {
    $receiptId = urldecode($match[1]);
    $receipts = marketplaceReceiptsRead($receiptPath);
    $remaining = array();
    foreach ($receipts as $receipt) {
        if (!is_array($receipt) || (string)(isset($receipt['receipt']) ? $receipt['receipt'] : '') !== $receiptId) {
            $remaining[] = $receipt;
        }
    }
    marketplaceReceiptsWrite($receiptPath, $remaining);
    http_response_code(200);
    die('{}');
}

// PromptProductPurchase uses this newer developer-product purchase URL.
// Purchases are local to the revival, so acknowledge the transaction without
// contacting Roblox or attempting to charge an account.
if (preg_match('#^/developer-products/v1/developer-products/(\d+)/purchase$#', $uri, $purchaseMatch)) {
    $purchaseBody = json_decode(file_get_contents('php://input'), true, 512, JSON_BIGINT_AS_STRING);
    if (!is_array($purchaseBody)) $purchaseBody = $_POST;
    $productId = (string)$purchaseMatch[1];
    require_once dirname(__FILE__) . '/marketplace-session.php';
    $joinedIdentity = marketplaceJoinSession();
    // Use the same local identity cookie as the join handlers. Explicit ids
    // support the local emulator's request-body flow when no cookie is sent.
    $playerId = isset($_COOKIE['userid']) ? (string)$_COOKIE['userid']
        : (isset($joinedIdentity['playerId']) ? (string)$joinedIdentity['playerId']
        : (isset($purchaseBody['playerId']) ? (string)$purchaseBody['playerId']
        : (isset($purchaseBody['PlayerId']) ? (string)$purchaseBody['PlayerId'] : '')));
    $placeId = isset($purchaseBody['placeId']) ? (string)$purchaseBody['placeId']
        : (isset($purchaseBody['PlaceId']) ? (string)$purchaseBody['PlaceId']
        : (isset($purchaseBody['saleLocationType'], $purchaseBody['saleLocationId']) && $purchaseBody['saleLocationType'] === 'Game'
            ? (string)$purchaseBody['saleLocationId']
        : (isset($_SERVER['HTTP_ROBLOX_PLACE_ID']) ? (string)$_SERVER['HTTP_ROBLOX_PLACE_ID'] : '0')));
    if (!preg_match('/^[1-9][0-9]*$/', $playerId) || !preg_match('/^[0-9]+$/', $placeId)) {
        // Log names only; authentication cookies and tokens must not be logged.
        error_log('Local purchase missing identity: bodyKeys=' . implode(',', array_keys($purchaseBody))
            . ' cookieNames=' . implode(',', array_keys($_COOKIE)));
        http_response_code(400);
        die('{"purchased":false,"reason":"Missing player identity in local request"}');
    }
    // validatePurchase accepts only ^[A-Za-z0-9]+$ tickets.
    $receiptId = md5(uniqid('local', true));
    $receipts = marketplaceReceiptsRead($receiptPath);
    $receipts[] = array(
        'playerId' => $playerId,
        'placeId' => $placeId,
        'receipt' => $receiptId,
        'productId' => $productId,
        'currencyType' => 'Robux',
        'currencySpent' => 1
    );
    marketplaceReceiptsWrite($receiptPath, $receipts);
    http_response_code(200);
    die(json_encode(array('purchased' => true, 'reason' => 'Success', 'statusCode' => 0, 'receipt' => $receiptId)));
}

// Legacy purchase URLs used by the 0.735 client. Purchases are local in the
// revival: acknowledge them so PromptProductPurchase/PromptGamePassPurchase
// can finish without attempting to charge a Roblox account.
if (preg_match('#^/v1/purchases/products/(\d+)$#', $uri)
    || preg_match('#^/game-passes/v1/game-passes/(\d+)/purchase$#', $uri, $purchaseMatch)) {
    $purchaseId = isset($purchaseMatch[1]) ? (string)$purchaseMatch[1] : '';
    if ($purchaseId !== '' && preg_match('/^\d+$/', $purchaseId)) {
        $body = json_decode(file_get_contents('php://input'), true, 512, JSON_BIGINT_AS_STRING);
        if (!is_array($body)) $body = $_POST;
        require_once dirname(__FILE__) . '/marketplace-session.php';
        $joinedIdentity = marketplaceJoinSession();
        $userId = isset($body['userId']) ? (string)$body['userId']
            : (isset($body['UserId']) ? (string)$body['UserId']
            : (isset($_COOKIE['userid']) ? (string)$_COOKIE['userid']
            : (isset($joinedIdentity['playerId']) ? (string)$joinedIdentity['playerId'] : '')));
        if (preg_match('/^\d+$/', $userId) && preg_match('#/game-passes/#', $uri)) {
            if (!isset($gamePassConfig['users']) || !is_array($gamePassConfig['users'])) $gamePassConfig['users'] = array();
            if (!isset($gamePassConfig['users'][$userId]) || !is_array($gamePassConfig['users'][$userId])) $gamePassConfig['users'][$userId] = array();
            $gamePassConfig['users'][$userId][$purchaseId] = true;
            @file_put_contents($marketplaceRoot . '/gamepasses.json', json_encode($gamePassConfig, JSON_PRETTY_PRINT));
        }
    }
    http_response_code(200);
    die('{"purchased":true,"reason":"Success","statusCode":0}');
}

// /oauth/v1/userinfo
if (strpos($uri, '/oauth/v1/userinfo') === 0) {
    http_response_code(200);
    die(json_encode([
        "sub" => "1",
        "name" => "Roblox",
        "nickname" => "Roblox",
        "preferred_username" => "Roblox",
        "created_at" => 1,
        "profile" => "https://www.roblox.com/users/1/profile",
        "picture" => "http://localhost/headshot",
        "age_bracket" => "Age13OrOver",
        "premium" => false,
        "roles" => [],
        "internal_user" => true
    ]));
}

// /oauth/v1/token/revoke
if (strpos($uri, '/oauth/v1/token/revoke') === 0) {
    http_response_code(200);
    die('{}');
}

// /oauth/v1/token
if (strpos($uri, '/oauth/v1/token') === 0) {
    http_response_code(200);
    die(json_encode([
        "access_token" => "REDACTED",
        "refresh_token" => "REDACTED",
        "token_type" => "Bearer",
        "expires_in" => 899,
        "id_token" => "REDACTED",
        "scope" => "age credentials openid premium profile roles"
    ]));
}

// /v2/logout
if (strpos($uri, '/v2/logout') === 0) {
    http_response_code(200);
    die('{"success":true}');
}

// /validate-machine
if (strpos($uri, '/validate-machine') === 0) {
    http_response_code(200);
    die('{"success":true}');
}

// /studio-open-place/v1/openplace
if (strpos($uri, '/studio-open-place/v1/openplace') === 0) {
    http_response_code(200);
    die(json_encode([
        "universe" => [
            "Id" => 1,
            "RootPlaceId" => 1,
            "Name" => "My Revival Game",
            "IsArchived" => false,
            "CreatorType" => "User",
            "CreatorTargetId" => 1,
            "PrivacyType" => "Public",
            "Created" => "2013-11-01T08:47:14.07+00:00",
            "Updated" => "2023-05-02T22:03:01.107+00:00"
        ],
        "teamCreateEnabled" => false,
        "place" => [
            "Creator" => [
                "CreatorType" => "User",
                "CreatorTargetId" => 1
            ]
        ]
    ]));
}

// /oauth/.well-known/openid-configuration
if (strpos($uri, '/oauth/.well-known/openid-configuration') === 0) {
    http_response_code(200);
    die(json_encode([
        "issuer" => "https://www.rbolock.tk/oauth/",
        "authorization_endpoint" => "https://www.rbolock.tk/oauth/v1/authorize",
        "token_endpoint" => "https://www.rbolock.tk/oauth/v1/token",
        "introspection_endpoint" => "https://www.rbolock.tk/oauth/v1/token/introspect",
        "revocation_endpoint" => "https://www.rbolock.tk/oauth/v1/token/revoke",
        "resources_endpoint" => "https://www.rbolock.tk/oauth/v1/token/resources",
        "userinfo_endpoint" => "https://www.rbolock.tk/oauth/v1/userinfo",
        "jwks_uri" => "https://www.rbolock.tk/oauth/v1/certs",
        "registration_endpoint" => "https://create.roblox.com/dashboard/credentials",
        "service_documentation" => "https://create.roblox.com/docs/reference/cloud",
        "scopes_supported" => ["openid","profile","email","verification","credentials","age","premium","roles"],
        "response_types_supported" => ["none","code"],
        "subject_types_supported" => ["public"],
        "id_token_signing_alg_values_supported" => ["ES256"],
        "claims_supported" => ["sub","type","iss","aud","exp","iat","nonce","name","nickname","preferred_username","created_at","profile","picture","email","email_verified","verified","age_bracket","premium","roles","internal_user"],
        "token_endpoint_auth_methods_supported" => ["client_secret_post","client_secret_basic"]
    ]));
}

// /product-experimentation-platform/v1/projects/1/values
if (strpos($uri, '/product-experimentation-platform/') === 0) {
    http_response_code(200);
    die('{"data":[]}');
}

// /universal-app-configuration/v1/behaviors/studio/content
if (strpos($uri, '/universal-app-configuration/v1/behaviors/studio/content') === 0) {
    http_response_code(200);
    die('{"AssetManager":{"EnableAudioImport":true},"BetaFeaturesDialog":{"ShowDetailsButton":true},"BulkImporter":{"ShowCostInfo":false,"Enabled":true,"FreeAudioDevForumUrl":"https://devforum.roblox.com/t/action-needed-upcoming-changes-to-asset-privacy-for-audio/1701697"},"CaptchaDialog":{"AppNameSpecifier":""},"ChallengeDialog":{"AppNameSpecifier":""},"ChatWidget":{"HasEmptyDisabledText":false},"CloudEditModel":{"ChatEnabled":true},"ExternalLoginDialog":{"CookieDomain":"","LoginUrl":""},"GameSettings":{"AutoTranslationAllowed":false,"AutoTranslationTargetLanguages":{},"DisablePrivateServersAndPaidAccess":false,"OptInLocationsRequirements":{},"PlayerAppDownloadLink":{},"SocialMediaReferencesAllowed":true,"ShowBadges":true,"ShowOptInLocations":false},"LoginManager":{"ShowExternalLogin":false,"HideStartPageUrlLinks":false,"ShowPrivacyPolicyLinks":true,"ShowExternalLoginLink":false,"UserFacingWebsite":"","WebView2SetupUrl":"https://create.roblox.com/docs/getting-started/setting-up-roblox-studio","DistributorType":"Global"},"luaToolboxAction":{"Enabled":true},"MassUpdater":{"VersionConflictErrMsg":"Studio.App.StudioDataModelLoadUtil.ErrorCannotOpenTCPlaceDueToVersionConflictGlobal"},"PlaceVersionHistoryDialog":{"CanOpenHelpPage":true,"CreateFooterBar":true},"PlayerEmulator":{"SocialMediaReferencesAllowed":true},"PublishPlaceAs":{"OptInLocationsRequirements":{},"PlayerAppDownloadLink":{},"ShowOptInLocations":false},"StudioUserPreferences":{"PreferredLocale":"en_US"},"StudioUtilities":{"AppNameSpecifier":"","PrivacyPolicyUrl":"https://en.help.roblox.com/hc/en-us/articles/115004630823-Roblox-Privacy-and-Cookie-Policy-","TermsOfUseUrl":"https://en.help.roblox.com/hc/en-us/articles/115004647846-Roblox-Terms-of-Use","ContactUsUrl":"https://www.roblox.com/support"},"Toolbox":{"DisableMarketplaceAndRecents":false,"ShowRobloxCreatedAssets":false,"MarketplaceDisabledCategories":"","Enabled":true,"HomeViewEnabledAssetTypes":"Model","MarketplaceShouldUsePluginCreatorWhitelist":false,"DisableRatings":false,"HideNonRelevanceSorts":true,"HideAssetConfigDistributeLearnMoreLink":false,"CreatorMarketplaceWebUrl":"https://create.roblox.com/store/","VerificationDocumentationUrl":"https://create.roblox.com/docs/production/publishing/creator-marketplace#verifying-your-account","AudioPrivacyLearnMoreUrl":"https://devforum.roblox.com/t/action-needed-upcoming-changes-to-asset-privacy-for-audio/1701697","SafetyLearnMoreUrl":"https://en.help.roblox.com/hc/en-us/articles/203313410","CreatorDashboardBaseUrl":"https://create.roblox.com/dashboard","MarketplaceAssetConfigUrl":"https://create.roblox.com/dashboard/creations/store/%s/configure","CreatorDashboardCatalogConfigUrlExtension":"/creations/catalog/%d/configure","AnnouncementConfiguration":{"ButtonKey":"Button_Default","Date":"2023-02-28 18:49:42","HeaderKey":"Header_02-28-2023","DescriptionKey":"Description_02-28-2023","Image":null,"LinkLocation":null,"LinkKey":"LinkText_Default","LatestUserId":"","IXPComparisonDefinitionKey":"QueryOptions","IXPComparisonVariableKey":"DomainSearchAlgorithmName"},"AssetConfigMessaging":{"showManageUniversePermissionsLink":true,"audioPublicationDisabledLink":"https://devforum.roblox.com/t/action-needed-upcoming-changes-to-asset-privacy-for-audio/1701697#can-i-change-the-privacy-settings-on-my-audio-assets-to-make-them-all-public-13"},"AssetConfigDistributionQuotas":{"Model":{"link":"https://create.roblox.com/docs/production/publishing/creator-store"},"Decal":{"link":"https://create.roblox.com/docs/production/publishing/creator-store"},"Mesh":{"link":"https://create.roblox.com/docs/production/publishing/creator-store"},"MeshPart":{"link":"https://create.roblox.com/docs/production/publishing/creator-store"},"Plugin":{"link":"https://create.roblox.com/docs/production/publishing/creator-store"}},"AssetTypesWithAssetConfigFiatPrice":{"Plugin":true,"Model":false}},"UpdateArbiter":{"IsChinaBuild":false},"WebView":{"CaptchaHost":"static.rbxcdn.com","ChallengeHost":"static.rbxcdn.com"},"WhatsNewWindow":{"Enabled":true,"DevForumRootUrl":"https://devforum.roblox.com/","DevForumUrlSuffix":"tags/c/36/studio"}}');
}

// /universal-app-configuration/v1/behaviors/app-policy/content
// /universal-app-configuration/v1/behaviors/app-patch/content
if (strpos($uri, '/universal-app-configuration/') === 0) {
    http_response_code(200);
    die('{}');
}

// /maintenance-status/v1/alerts/alert-info
if (strpos($uri, '/maintenance-status/') === 0) {
    http_response_code(200);
    die('{"alerts":[]}');
}

// Home/Discover uses this local catalog. Keep it separate from the general
// game endpoints so one configured experience is always visible on Home.
$homeGames = array();
$homeGamesPath = __DIR__ . '/home-games.json';
if (is_file($homeGamesPath)) {
    $homeGamesConfig = json_decode(file_get_contents($homeGamesPath), true);
    if (is_array($homeGamesConfig) && isset($homeGamesConfig['games']) && is_array($homeGamesConfig['games'])) {
        $homeGames = $homeGamesConfig['games'];
    }
}

if (strpos($uri, '/explore-api/v1/get-sorts') === 0) {
    http_response_code(200);
    die(json_encode(array(
        'header' => array('sorts' => null, 'layoutData' => new stdClass()),
        'sorts' => array(array(
            'contentType' => 'Games', 'gameSetTypeId' => 23, 'gameSetTargetId' => 1,
            'primarySortId' => 23, 'secondarySortId' => 1, 'id' => 'RBLXHUB_Forever',
            'sortId' => 'top-trending', 'sortDisplayName' => 'Featured',
            'topicLayoutData' => new stdClass(), 'treatmentType' => 'Carousel'
        ))
    )));
}

if (strpos($uri, '/explore-api/v1/get-sort-content') === 0) {
    $games = array();
    foreach ($homeGames as $homeGame) {
        if (!is_array($homeGame) || !isset($homeGame['universeId']) || !is_numeric($homeGame['universeId'])) continue;
        $game = $homeGame;
        $game['universeId'] = (int)$game['universeId'];
        $game['rootPlaceId'] = isset($game['rootPlaceId']) ? (int)$game['rootPlaceId'] : $game['universeId'];
        $game['playerCount'] = isset($game['playerCount']) ? (int)$game['playerCount'] : 0;
        $game['totalUpVotes'] = isset($game['totalUpVotes']) ? (int)$game['totalUpVotes'] : 0;
        $game['totalDownVotes'] = isset($game['totalDownVotes']) ? (int)$game['totalDownVotes'] : 0;
        $game['minimumAge'] = 0;
        $game['ageRecommendationDisplayName'] = 'Maturity: Minimal';
        $game['contentMaturity'] = 'minimal';
        $game['genreL1'] = isset($game['genre']) ? (string)$game['genre'] : '';
        unset($game['iconImageAssetId'], $game['price'], $game['creatorType'], $game['creatorId']);
        $games[] = $game;
    }
    http_response_code(200);
    die(json_encode(array(
        'contentType' => 'Games', 'gameSetTypeId' => 23, 'gameSetTargetId' => 1,
        'primarySortId' => 23, 'secondarySortId' => 1, 'sortId' => 'top-trending',
        'appliedFilters' => 'device=computer,age=all,country=all', 'sortDisplayName' => 'Featured',
        'subtitle' => '', 'topicLayoutData' => array('infoText' => '', 'playButtonStyle' => 'Disabled'),
        'treatmentType' => 'Carousel', 'games' => $games
    )));
}

// /discovery-api/omni-recommendation
if (strpos($uri, '/discovery-api/') === 0) {
    $recommendations = array();
    $metadata = new stdClass();
    foreach ($homeGames as $homeGame) {
        if (!is_array($homeGame) || !isset($homeGame['universeId']) || !is_numeric($homeGame['universeId'])) continue;
        $id = (int)$homeGame['universeId'];
        $entry = $homeGame;
        unset($entry['iconImageAssetId']);
        $entry['universeId'] = $id;
        $entry['rootPlaceId'] = isset($entry['rootPlaceId']) ? (int)$entry['rootPlaceId'] : $id;
        $entry['layoutDataBySort'] = array('1' => new stdClass(), '100000014' => new stdClass());
        $metadata->{(string)$id} = $entry;
        $recommendations[] = array('contentType' => 'Game', 'contentId' => $id, 'contentStringId' => (string)$id, 'contentMetadata' => array('Score' => '0'));
    }
    while (count($recommendations) > 0 && count($recommendations) < 4) $recommendations[] = $recommendations[0];
    http_response_code(200);
    die(json_encode(array(
        'pageType' => 'Home', 'requestId' => uniqid('local-home-', true), 'sortsRefreshInterval' => 300,
        'sorts' => array(array('topic' => 'Featured', 'topicId' => 100000014, 'treatmentType' => 'SortlessGrid', 'recommendationList' => $recommendations, 'nextPageTokenForTopic' => null, 'numberOfRows' => 1, 'topicLayoutData' => new stdClass())),
        'contentMetadata' => array('Game' => $metadata, 'CatalogAsset' => new stdClass(), 'CatalogBundle' => new stdClass(), 'RecommendedFriend' => new stdClass(), 'GameCoPlay' => new stdClass()),
        'nextPageToken' => '', 'isSessionExpired' => false, 'globalLayoutData' => new stdClass(), 'isPartialFeed' => false, 'DebugInfoGroups' => false
    )));
}

// /user-heartbeats-api/pulse
// /user-heartbeats-api/action-report
if (strpos($uri, '/user-heartbeats-api/') === 0) {
    http_response_code(200);
    die('{}');
}

// /upsellcard/type
if (strpos($uri, '/upsellcard/') === 0) {
    http_response_code(200);
    die('{"data":null}');
}

// /oauth2/v1/metadata
if (strpos($uri, '/oauth2/v1/metadata') === 0) {
    http_response_code(200);
    die(json_encode([
        "issuer" => "https://apis.rbolock.tk",
        "authorization_endpoint" => "https://apis.rbolock.tk/oauth2/v1/authorize",
        "token_endpoint" => "https://apis.rbolock.tk/oauth2/v1/token",
        "userinfo_endpoint" => "https://apis.rbolock.tk/oauth2/v1/userinfo",
        "jwks_uri" => "https://apis.rbolock.tk/oauth2/v1/certs",
        "response_types_supported" => ["code"],
        "subject_types_supported" => ["public"],
        "id_token_signing_alg_values_supported" => ["RS256"],
        "scopes_supported" => ["openid", "profile", "email"],
        "token_endpoint_auth_methods_supported" => ["client_secret_post"],
        "claims_supported" => ["sub", "name", "email"]
    ]));
}

// /oauth2/
if (strpos($uri, '/oauth2/') === 0) {
    http_response_code(200);
    die('{}');
}

http_response_code(200);
die('{}');
?>
