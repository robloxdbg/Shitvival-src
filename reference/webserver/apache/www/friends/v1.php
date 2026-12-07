<?php
header('Content-Type: application/json');

// The local account has no friends. Match Roblox's empty responses without
// making a network request for every friends-related endpoint.
$requestPath = parse_url(isset($_SERVER['REQUEST_URI']) ? $_SERVER['REQUEST_URI'] : '/', PHP_URL_PATH);
$requestPath = is_string($requestPath) ? $requestPath : '/';

http_response_code(200);
if (preg_match('#/count/?$#i', $requestPath)) {
    die('{"count":0}');
}

die('{"data":[]}');
