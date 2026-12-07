<?php

header('Content-Type: application/json');

$avatarDir   = __DIR__ . "/avatars/";
$defaultFile = $avatarDir . "default.json";


$userId = isset($_GET['userId']) ? $_GET['userId'] : null;

if (!$userId || !preg_match('/^[1-9][0-9]*$/', $userId)) {
    // No valid userId — serve default
    echo file_exists($defaultFile) ? file_get_contents($defaultFile) : '{}';
    exit;
}


$cacheFile = $avatarDir . $userId . ".json";

if (file_exists($cacheFile) && filesize($cacheFile) > 0) {
    echo file_get_contents($cacheFile);
    exit;
}


$robloxUrl = "https://avatar.roblox.com/v2/avatar/avatar-fetch?userId=" . $userId;

$ch = curl_init();
curl_setopt($ch, CURLOPT_URL,            $robloxUrl);
curl_setopt($ch, CURLOPT_RETURNTRANSFER, true);
curl_setopt($ch, CURLOPT_TIMEOUT,        15);
curl_setopt($ch, CURLOPT_CONNECTTIMEOUT, 8);
curl_setopt($ch, CURLOPT_FOLLOWLOCATION, true);
curl_setopt($ch, CURLOPT_MAXREDIRS,      5);
curl_setopt($ch, CURLOPT_USERAGENT,      "Roblox/WinInet");
curl_setopt($ch, CURLOPT_SSL_VERIFYPEER, false);
curl_setopt($ch, CURLOPT_SSL_VERIFYHOST, false);
$response = curl_exec($ch);
$httpCode = curl_getinfo($ch, CURLINFO_HTTP_CODE);
curl_close($ch);


$isValid = false;
if ($response !== false && $httpCode === 200) {
    $decoded = json_decode($response, true);
    if (json_last_error() === JSON_ERROR_NONE && is_array($decoded)) {
        $isValid = true;
    }
}

if ($isValid) {
    // Make sure avatars/ directory exists
    if (!is_dir($avatarDir)) {
        mkdir($avatarDir, 0755, true);
    }

    // Save to disk — next request will be served from cache
    file_put_contents($cacheFile, $response);
    echo $response;
    exit;
}


error_log("avatar-fetch.php: failed to fetch userId=$userId from Roblox (HTTP $httpCode)");
echo file_exists($defaultFile) ? file_get_contents($defaultFile) : '{}';