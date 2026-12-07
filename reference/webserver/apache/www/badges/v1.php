<?php
header('Content-Type: application/json');

$configPath = __DIR__ . '/config.json';
$config = array('users' => array());
if (is_file($configPath)) {
    $configData = json_decode(file_get_contents($configPath), true);
    if (is_array($configData) && isset($configData['users']) && is_array($configData['users'])) {
        $config['users'] = $configData['users'];
    }
}

$requestPath = parse_url(
    isset($_SERVER['REQUEST_URI']) ? $_SERVER['REQUEST_URI'] : '/',
    PHP_URL_PATH
);
$requestPath = is_string($requestPath) ? $requestPath : '/';

// BadgeService:GetBadgeInfoAsync uses this metadata route.  Handle it before
// the user-ownership router below, otherwise a valid badge is incorrectly
// rejected as "User not found".  Serve the local cache first and only contact
// Roblox once for badge ids that have not been cached yet.
if (preg_match('#^/v1/badges/([0-9]+)/?$#i', $requestPath, $matches)) {
    $badgeId = $matches[1];
    $cacheDirectory = __DIR__ . '/cache';
    $cachePath = $cacheDirectory . '/' . $badgeId . '.json';

    if (is_file($cachePath) && filesize($cachePath) > 0) {
        $cachedBody = file_get_contents($cachePath);
        $cachedBadge = json_decode($cachedBody, true, 512, JSON_BIGINT_AS_STRING);
        if (is_array($cachedBadge) && isset($cachedBadge['id']) && isset($cachedBadge['name'])) {
            http_response_code(200);
            header('Cache-Control: public, max-age=86400');
            die($cachedBody);
        }
    }

    $curl = curl_init('https://badges.roblox.com/v1/badges/' . $badgeId);
    curl_setopt_array($curl, array(
        CURLOPT_RETURNTRANSFER => true,
        CURLOPT_FOLLOWLOCATION => true,
        CURLOPT_CONNECTTIMEOUT => 8,
        CURLOPT_TIMEOUT => 20,
        CURLOPT_SSL_VERIFYHOST => 0,
        CURLOPT_SSL_VERIFYPEER => false,
        CURLOPT_HTTPHEADER => array('Accept: application/json'),
        CURLOPT_USERAGENT => 'Roblox/WinInetRobloxApp',
    ));
    $responseBody = curl_exec($curl);
    $responseCode = (int)curl_getinfo($curl, CURLINFO_HTTP_CODE);
    curl_close($curl);

    $badge = is_string($responseBody)
        ? json_decode($responseBody, true, 512, JSON_BIGINT_AS_STRING)
        : null;
    if ($responseCode >= 200 && $responseCode < 300
        && is_array($badge) && isset($badge['id']) && isset($badge['name'])) {
        if (!is_dir($cacheDirectory)) mkdir($cacheDirectory, 0755, true);
        file_put_contents($cachePath, $responseBody, LOCK_EX);
        http_response_code(200);
        header('Cache-Control: public, max-age=86400');
        die($responseBody);
    }

    if ($responseCode >= 400 && $responseCode < 600 && is_string($responseBody) && trim($responseBody) !== '') {
        http_response_code($responseCode);
        die($responseBody);
    }

    http_response_code(502);
    die(json_encode(array('errors' => array(array(
        'code' => 0,
        'message' => 'Could not fetch badge details'
    )))));
}

$userId = null;
if (preg_match('#^/v1/users/([0-9]+)/badges(?:/([0-9]+)/(?:award-badge|awarded-date)|/awarded-dates)?/?$#i', $requestPath, $matches)) {
    $userId = $matches[1];
}

if ($userId === null) {
    http_response_code(404);
    die(json_encode(array('errors' => array(array(
        'code' => 1,
        'message' => 'User not found'
    )))));
}

$userBadges = isset($config['users'][(string) $userId])
    && is_array($config['users'][(string) $userId])
    ? $config['users'][(string) $userId]
    : array();

// BadgeService:UserHasBadgeAsync uses the singular awarded-date endpoint.
if (preg_match('#^/v1/users/[0-9]+/badges/([0-9]+)/awarded-date/?$#i', $requestPath, $matches)) {
    $badgeId = $matches[1];
    if (empty($userBadges[(string) $badgeId])) {
        // BadgeService:UserHasBadgeAsync expects an ordinary successful
        // lookup when the badge is absent, so it can resolve false. A 404
        // is treated by Studio as a failed async request and can stall
        // player initialization.
        http_response_code(200);
        die('{"badgeId":' . $badgeId . ',"awardedDate":null}');
    }

    http_response_code(200);
    die('{"badgeId":' . $badgeId
        . ',"awardedDate":"2022-02-08T02:17:11.193Z"}');
}

// BadgeService:AwardBadge requires creatorId in a successful JSON response.
// The client reads this value without checking whether the key exists, so an
// empty object can terminate Studio after the award request completes.
if (preg_match('#^/v1/users/[0-9]+/badges/([0-9]+)/award-badge/?$#i', $requestPath, $matches)) {
    if (strtoupper(isset($_SERVER['REQUEST_METHOD']) ? $_SERVER['REQUEST_METHOD'] : 'GET') !== 'POST') {
        http_response_code(405);
        die(json_encode(array('errors' => array(array(
            'code' => 2,
            'message' => 'Method Not Allowed'
        )))));
    }

    $badgeId = $matches[1];
    if (!isset($config['users'][(string) $userId]) || !is_array($config['users'][(string) $userId])) {
        $config['users'][(string) $userId] = array();
    }
    $config['users'][(string) $userId][(string) $badgeId] = true;

    $encodedConfig = json_encode($config, JSON_PRETTY_PRINT | JSON_UNESCAPED_SLASHES);
    if ($encodedConfig === false || file_put_contents($configPath, $encodedConfig . PHP_EOL, LOCK_EX) === false) {
        http_response_code(500);
        die(json_encode(array('errors' => array(array(
            'code' => 3,
            'message' => 'Unable to save badge award'
        )))));
    }

    http_response_code(200);
    die('{"creatorId":1}');
}

$badgeIds = array();
if (isset($_GET['badgeIds'])) {
    $rawBadgeIds = is_array($_GET['badgeIds']) ? $_GET['badgeIds'] : array($_GET['badgeIds']);
    foreach ($rawBadgeIds as $rawBadgeId) {
        foreach (explode(',', (string) $rawBadgeId) as $badgeId) {
            $badgeId = trim($badgeId);
            if ($badgeId !== '' && ctype_digit($badgeId)) {
                $badgeIds[$badgeId] = true;
            }
        }
    }
}

$ownedBadges = array();
foreach (array_keys($badgeIds) as $badgeId) {
    if (!empty($userBadges[(string) $badgeId])) {
        $ownedBadges[] = $badgeId;
    }
}

http_response_code(200);
$responseItems = array();
foreach ($ownedBadges as $badgeId) {
    $responseItems[] = '{"badgeId":' . $badgeId
        . ',"awardedDate":"2022-02-08T02:17:11.193Z"}';
}
die('{"data":[' . implode(',', $responseItems) . ']}');
