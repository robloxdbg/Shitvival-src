<?php
date_default_timezone_set('UTC');
header('Content-Type: application/json');
require_once dirname(__FILE__) . '/../config/user.php';
$userConfig = localUserConfig();

$uri = strtok($_SERVER['REQUEST_URI'], '?');
$uri = '/' . ltrim($uri, '/');

// /v2/logout
if (strpos($uri, '/v2/logout') === 0) {
    http_response_code(200);
    die('{"success":true}');
}

// /v2/login
if (strpos($uri, '/v2/login') === 0) {
    http_response_code(200);
    die(json_encode(array('userId' => $userConfig['id'], 'isBanned' => false)));
}

http_response_code(200);
die('{}');
?>
