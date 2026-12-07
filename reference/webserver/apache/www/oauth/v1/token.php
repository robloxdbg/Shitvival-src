<?php
date_default_timezone_set('UTC');

// Set ROBLOSECURITY only on www.rbolock.tk (not the whole domain) so it doesn't affect the player
header('Set-Cookie: .ROBLOSECURITY=REDACTED; Path=/; Domain=www.rbolock.tk; Secure; SameSite=None');

header('Content-Type: application/json');
echo json_encode([
    "access_token" => "REDACTED",
    "refresh_token" => "rbolock-refresh-token-static",
    "token_type" => "Bearer",
    "expires_in" => 31536000,
    "id_token" => "REDACTED",
    "scope" => "age credentials openid premium profile roles"
]);
?>
