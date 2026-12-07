<?php
header('Content-Type: application/json');

if ($_SERVER['REQUEST_METHOD'] !== 'GET') {
    http_response_code(405);
    die('{"errors":[{"code":0,"message":"Method not allowed"}]}');
}

http_response_code(200);
die('{"applicationSettings":{}}');