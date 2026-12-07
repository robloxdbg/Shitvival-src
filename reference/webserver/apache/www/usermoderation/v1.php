<?php
date_default_timezone_set('UTC');
header('Content-Type: application/json');

$uri = strtok($_SERVER['REQUEST_URI'], '?');
$uri = '/' . ltrim($uri, '/');

// /v1/not-approved
if (strpos($uri, '/v1/not-approved') === 0) {
    http_response_code(200);
    die('{"notApproved":false}');
}

http_response_code(200);
die('{}');
?>
