<?php
header('Set-Cookie: .ROBLOSECURITY=REDACTED; Path=/; Domain=.rbolock.tk; Secure; SameSite=None');
header('Content-Type: application/json');
echo json_encode([
    "keys" => [[
        "kty" => "EC",
        "crv" => "P-256",
        "kid" => "rbolock-key-1",
        "use" => "sig",
        "alg" => "ES256",
        "x" => "OZC64mYuoR2j8nPNLf-MqlroheUroHMT7qb4Cord1Bc",
        "y" => "W0YhP4lO5jiMinLaPL8iXYM_bmD9rvYytvxMRljfi3o"
    ]]
]);
?>
