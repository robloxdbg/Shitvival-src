<?php
function json_response($data, $status = 200) {
    http_response_code($status);
    header('Content-Type: application/json');
    die(json_encode($data));
}

function error_response($message, $code = 0, $status = 400) {
    http_response_code($status);
    header('Content-Type: application/json');
    die('{"errors":[{"code":' . $code . ',"message":"' . addslashes($message) . '"}]}');
}

function require_method($method) {
    if ($_SERVER['REQUEST_METHOD'] !== strtoupper($method)) {
        http_response_code(405);
        die('{"errors":[{"code":0,"message":"Method not allowed"}]}');
    }
}
