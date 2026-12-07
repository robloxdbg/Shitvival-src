<?php
header('Set-Cookie: .ROBLOSECURITY=REDACTED; Path=/; Domain=.rbolock.tk; Secure; SameSite=None');
date_default_timezone_set('UTC');
header('Content-Type: application/json');
require_once dirname(__FILE__) . '/../../config/user.php';
$userConfig = localUserConfig();
echo json_encode([
    "sub" => (string)$userConfig['id'],
    "name" => $userConfig['displayName'],
    "nickname" => $userConfig['displayName'],
    "preferred_username" => $userConfig['username'],
    "created_at" => 1,
    "profile" => "https://www.roblox.com/users/" . $userConfig['id'] . "/profile",
    "picture" => "http://localhost/headshot",
    "age_bracket" => "Age13OrOver",
    "premium" => false,
    "roles" => [],
    "internal_user" => false
]);
?>
