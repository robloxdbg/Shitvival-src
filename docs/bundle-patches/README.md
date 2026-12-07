# Captured bundle patch ledger

Daily reward work was cancelled. The Robux HTML, embedded payload, shipped daily implementation and economy APIs are unchanged by this patch set.

## Community member labels

- Original: `pages/archived-static/js/8572bd95fd1c3e96b8ed7e644153460692e84098198b183a1c201a0f1e390bef-GroupDetails.js`.
- Patched: `server/src/Rbx.Api/Site/brand/GroupDetails.ryzon.js`, served as `/brand/GroupDetails.ryzon.js` with explicit `application/javascript; charset=utf-8`.
- Complete old → new fragments and input/output SHA-256 hashes: [`group-details.json`](group-details.json).
- Exact original header helper, quoted before editing: [`before/community-label.js`](before/community-label.js).
- Discovery card function `w`: `t?y.members[a][o]:y.followers[a][o]` → `y.members[a][o]`.
- Community header function `rd`: `t?nd.members[o][i]:nd.followers[o][i]` → `nd.members[o][i]`.
- Membership sidebar function `k`: `e?U.members[n][i]:U.followers[n][i]` → `U.members[n][i]`.

The memberships API also returns its missing `group.hasSocialModules=true` field, so the captured profile community card selects its member label instead of the follower fallback. Member counts are still computed from stored group memberships.

The functions keep their original state/prop names, count, number formatting and singular/plural handling. No JSON fields or HTML labels are changed. `LocaleHtmlMiddleware` maps only the original GroupDetails script URL to the local patch and stamps it with `ryzon-chat-members-20261201-4`. It inserts no markup. The rest of the captured file remains byte-for-byte unchanged.

Rebuild with `python tools/bundle-patches/build_group_labels.py`. A capture checksum mismatch or missing/repeated fragment stops the rebuild. Review the changed capture and update this ledger deliberately before refreshing.

## Direct messages and notifications

The requested messaging surface is the captured bottom-right ReactChat widget. Its existing inbox is not being replaced or redesigned. The notification bell remains the captured Sendr client. The captured `ReactChat` root `gB` used `P=!k.isLoading&&k.conversations.length>0` as its start-chat listener gate. That prevents accounts with zero conversations from creating their first DM. The patch changes only this condition to `P=!k.isLoading&&null===k.chatDisabledReason&&k.isChatVisible`, preserving disabled-chat/privacy handling.

- Exact original root: [`before/react-chat-root.js`](before/react-chat-root.js).
- Old/new fragment, source/output paths and hashes: [`react-chat.json`](react-chat.json).
- Original `/cdn/js/edb18e0e9db6584e6f19ac8e9aafde8d9ee449143717dbb22477e0bbea22e992-ReactChat.js` redirects to the explicitly mapped `/brand/ReactChat.ryzon.js` route with the middleware's versioned cache-buster.
- Live browser verification sends and receives a two-way reply in the captured lower-right widget without reloading; a separate check starts a fresh thread from the captured profile Chat action.

The duplicate `/users/v1/users/authenticated` action in AccountController was removed; AuthController remains the canonical handler. The duplicate produced an ambiguous route/HTTP 500 during authenticated profile checks.

## Staff badge

`Site/brand/brand.css` retains its current-color SVG mask for `.icon-filled-tilt` and `.icon-regular-tilt`. Its path used font-style upward Y coordinates in SVG's downward Y coordinate system. Wrapping the path in `translate(0 256) scale(1 -1)` restores the intended orientation. The mask still inherits its theme color, preserving black/light-mode and white/dark-mode variants. The verified checkmark selector is untouched.
