<?php
header('Content-Type: application/json');
require_once dirname(__FILE__) . '/../../../config/user.php';
$localUser = localUserConfig();

$inputBody = file_get_contents('php://input');

// Handle gzip-compressed request bodies
if (strlen($inputBody) >= 2 && ord($inputBody[0]) === 0x1f && ord($inputBody[1]) === 0x8b) {
    $decoded = @gzdecode($inputBody);
    if ($decoded !== false) $inputBody = $decoded;
}

$data = json_decode($inputBody, true, 512, JSON_BIGINT_AS_STRING);

$requestedUsername = isset($data['usernames'][0]) ? $data['usernames'][0] : 'Roblox';

if (strcasecmp($requestedUsername, $localUser['username']) === 0) {
    http_response_code(200);
    die(json_encode(array('data' => array(array(
        'requestedUsername' => $requestedUsername,
        'hasVerifiedBadge' => $localUser['hasVerifiedBadge'],
        'id' => $localUser['id'],
        'name' => $localUser['username'],
        'displayName' => $localUser['displayName']
    )))));
}

// Forward to real Roblox
$ch = curl_init();
curl_setopt($ch, CURLOPT_URL,            'https://users.roblox.com/v1/usernames/users');
curl_setopt($ch, CURLOPT_POST,           true);
curl_setopt($ch, CURLOPT_POSTFIELDS,     $inputBody);
curl_setopt($ch, CURLOPT_HTTPHEADER,     array('Content-Type: application/json'));
curl_setopt($ch, CURLOPT_RETURNTRANSFER, true);
curl_setopt($ch, CURLOPT_FOLLOWLOCATION, false);
curl_setopt($ch, CURLOPT_CONNECTTIMEOUT, 10);
curl_setopt($ch, CURLOPT_TIMEOUT,        60);
curl_setopt($ch, CURLOPT_SSL_VERIFYHOST, 0);
curl_setopt($ch, CURLOPT_SSL_VERIFYPEER, 0);
$response = curl_exec($ch);
curl_close($ch);

// Validate response
$parsed = json_decode($response, true);
if ($response !== false && isset($parsed['data']) && count($parsed['data']) > 0) {
    die($response);
}

// Fallback if Roblox unreachable or returned empty
die('{"data":[{"requestedUsername":"' . addslashes($requestedUsername) . '","hasVerifiedBadge":false,"id":1,"name":"' . addslashes($requestedUsername) . '","displayName":"' . addslashes($requestedUsername) . '"}]}');
?>
