<?php
require_once dirname(__FILE__) . '/../config/user.php';
$localUser = localUserConfig();
$USERS = array(
    array(
        'id'           => $localUser['id'],
        'name'         => $localUser['username'],
        'display_name' => $localUser['displayName'],
    )
);

$TICKETS = array();
$TICKETS_FILE = dirname(__FILE__) . '/data/tickets.php';

function get_authenticated_user() {
    global $USERS;
    // On a local revival server, always return the default user
    return $USERS[0];
}

function generate_auth_ticket($user_id) {
    global $TICKETS_FILE;
    $ticket = sha1(uniqid(mt_rand(), true) . $user_id . microtime());
    $tickets = file_exists($TICKETS_FILE) ? include $TICKETS_FILE : array();
    $now = time();
    foreach ($tickets as $key => $t) {
        if ($t['expires_at'] < $now) unset($tickets[$key]);
    }
    $tickets[] = array(
        'ticket'     => $ticket,
        'user_id'    => $user_id,
        'expires_at' => $now + 120
    );
    $export = var_export(array_values($tickets), true);
    file_put_contents($TICKETS_FILE, "<?php\nreturn " . $export . ";\n");
    return $ticket;
}

function validate_auth_ticket($ticket) {
    global $TICKETS_FILE;
    $tickets = file_exists($TICKETS_FILE) ? include $TICKETS_FILE : array();
    $now = time();
    $found_user_id = false;
    $remaining = array();
    foreach ($tickets as $t) {
        if ($t['ticket'] === $ticket && $t['expires_at'] > $now) {
            $found_user_id = $t['user_id'];
        } else {
            $remaining[] = $t;
        }
    }
    $export = var_export($remaining, true);
    file_put_contents($TICKETS_FILE, "<?php\nreturn " . $export . ";\n");
    return $found_user_id;
}
