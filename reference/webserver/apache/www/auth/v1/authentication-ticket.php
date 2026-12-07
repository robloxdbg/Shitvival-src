<?php
require_once dirname(__FILE__) . '/../../shared/auth_helper.php';
require_once dirname(__FILE__) . '/../../shared/response_helper.php';

header('Content-Type: application/json');

// Client must POST to this endpoint
if ($_SERVER['REQUEST_METHOD'] !== 'POST') {
    http_response_code(405);
    die('{"errors":[{"code":0,"message":"Method not allowed"}]}');
}

// Validate the .ROBLOSECURITY cookie
$user = get_authenticated_user();
if (!$user) {
    http_response_code(401);
    die('{"errors":[{"code":0,"message":"Unauthorized"}]}');
}

// Generate a one time ticket tied to this user
$ticket = generate_auth_ticket($user['id']);

// Roblox client expects the ticket in the RESPONSE HEADER, not the body
header('RBX-Authentication-Ticket: ' . $ticket);

// Body is just empty JSON
http_response_code(200);
die('{}');