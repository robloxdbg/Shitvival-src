<?php
header('Content-Type: application/json');

$uri = strtok($_SERVER['REQUEST_URI'], '?');

// /v1/email
if ($uri === '/v1/email') {
    http_response_code(200);
    die('{"emailAddress":null,"verified":false,"canBypassPasswordForEmailUpdate":false}');
}

http_response_code(200);
die('{}');
