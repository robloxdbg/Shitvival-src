# Rbx.Api: website backend (C# / ASP.NET Core 8 + PostgreSQL)

Compatibility implementation, not original Roblox code. Response shapes follow the public Roblox web-API conventions
(`{ data, previousPageCursor, nextPageCursor }`, error envelope `{ errors: [{ code, message }] }`, CSRF handshake).
They have not been verified against 2024 captures. Each contract is marked as "unverified shape" until a capture confirms it.

## Run
    cp .env.example .env            # fill in connection strings + DEV_SEED_PASSWORD
    dotnet ef database update --project src/Rbx.Api
    dotnet run --project src/Rbx.Api -- --seed-dev   # optional dev fixtures (source = DevFixture)
    dotnet run --project src/Rbx.Api
    dotnet test                                       # needs ConnectionStrings__Test (disposable DB; tables are truncated)

## Security model
- Session: random 256-bit cookie `rbx_session` (HttpOnly, SameSite=Lax, Secure configurable); only SHA-256 stored.
- CSRF: signed-in writes need `x-csrf-token`; missing or wrong token returns 403 with the valid token in the response header.
- Passwords: ASP.NET Core Identity `PasswordHasher` (PBKDF2). Failed logins are rate limited (5 per minute per username, in-memory).
- Ownership, balances, roles and moderation state are decided server-side only. No endpoint credits Robux;
  debits use a single conditional UPDATE inside a DB transaction.

## API reference
Verification column: **2022E-shape** = response shape matches a response in the Hamblo 2022E cache (a 2022 source, so it
is NOT verified for 2024); **reconstructed** = our own compatible design with no historical capture behind it.
No endpoint is verified against a 2024 capture yet (see `research/EVIDENCE_MATRIX.md`).
Writes need the session cookie plus `x-csrf-token`. Errors: `{ "errors": [{ "code", "message" }] }`.
Paged lists: `{ previousPageCursor, nextPageCursor, data }`, opaque `cursor` param, `limit` from a fixed set.

### Accounts, profiles, social
| Method | Path | Auth | Request | Response | Verification |
|---|---|---|---|---|---|
| POST | /v1/signup | - | `{username,password,birthday}` | `{userId}` + cookie + `x-csrf-token` | reconstructed |
| POST | /v2/login | - | `{ctype:"Username",cvalue,password}` | `{user:{id,name,displayName}}` | reconstructed |
| POST | /v2/logout | session | - | `{}` | reconstructed |
| GET | /v1/users/authenticated | session | - | `{id,name,displayName}`; 401 signed out | reconstructed |
| GET | /v1/users/{id} | - | - | `{id,name,displayName,description,created,isBanned}` | reconstructed |
| GET | /v1/users/{id}/profile-counts | - | - | `{friends,followers,following}` | reconstructed |
| POST | /v1/description | session | `{description}` (max 1000) | `{description}` | reconstructed |
| GET | /v1/users/search | - | `keyword` (3-50), `limit` 10/25/50/100, `cursor` | paged `{id,name,displayName}` | reconstructed |
| GET | /v1/users/{id}/friends, /friends/count | - | - | `{data}` / `{count}` | reconstructed |
| GET | /v1/my/friends/requests | session | - | `{data:[{id,name,displayName,created}]}` | reconstructed |
| POST | /v1/users/{id}/request-friendship, accept-friend-request, decline-friend-request, unfriend, follow, unfollow | session | - | `{success:true}` | reconstructed |

### Groups
| Method | Path | Auth | Notes | Verification |
|---|---|---|---|---|
| POST | /v1/groups/create | session | `{name,description,publicGroup}`; costs `Groups:CreateCostRobux` | reconstructed |
| GET | /v1/groups/{id}, /roles, /users, /membership; /v1/groups/search; /v1/users/{id}/groups/roles | - | | reconstructed |
| POST / DELETE | /v1/groups/{id}/users[/{userId}] | session | join / leave / kick by rank | reconstructed |
| GET / POST / DELETE | /v1/groups/{id}/join-requests[/users/{userId}] | manager | | reconstructed |
| GET / POST | /v2/groups/{id}/wall/posts; DELETE /v1/groups/{id}/wall/posts/{postId} | read -, post member | | reconstructed |

### Catalog
| Method | Path | Auth | Request | Response | Verification |
|---|---|---|---|---|---|
| GET | /v1/search/items | - | `keyword`, `category`, `subcategory`, `assetTypes=8,41`, `creatorName`, `creatorType` (User/Group), `minPrice`, `maxPrice`, `includeNotForSale`, `sortType` (0 Relevance, 1 MostFavorited, 3 RecentlyUpdated, 4 PriceLowToHigh, 5 PriceHighToLow, 6 RecentlyCreated), `limit` 10/28/30/60/120, `cursor` | paged `{id,itemType}` plus `keyword` | reconstructed (two-step search-then-details layout mirrors the public API; field set unverified) |
| GET | /v1/catalog/items/{id}/details?itemType=Asset | - | | item record (below) incl. `isOwned` when signed in | reconstructed |
| POST | /v1/catalog/items/details | - | `{items:[{itemType,id}]}` max 120 | `{data:[item record]}` (unknown ids omitted) | reconstructed |
| POST | /v1/catalog/items/{id}/sale | creator / group manager | `{isForSale,priceRobux}` | `{id,isForSale,price}` | reconstructed |
| GET | /v1/catalog/categories | - | | categories with asset types | reconstructed names |
| GET | /v1/asset-to-category, /v1/asset-to-subcategory | - | | `{ "assetTypeId": id }` | **2022E-shape** (identical maps) |

Item record: `id,itemType,assetType,assetTypeName,name,description,creatorType,creatorTargetId,creatorName,price,priceStatus,
isForSale,premiumOnly,itemRestrictions,totalQuantity,unitsAvailableForConsumption,offSaleDeadline,favoriteCount,created,updated,isOwned`.

### Purchases and inventory
| Method | Path | Auth | Request | Response | Verification |
|---|---|---|---|---|---|
| POST | /v1/purchases/products/{itemId} | session | `{expectedPrice, expectedCreatorTargetId?}` | `{purchased,reason,productId,price,userAssetId,serialNumber}` | reconstructed |
| GET | /v2/users/{id}/inventory | - (respects privacy) | `assetTypes`, `limit` 10/25/50/100, `cursor`, `sortOrder` Asc/Desc | paged `{userAssetId,assetId,assetName,assetType,assetTypeName,serialNumber,created}` | reconstructed |
| GET | /v1/users/{id}/items/{itemType}/{itemId}/is-owned | - (respects privacy) | | bare `true`/`false` | reconstructed |
| GET | /v1/users/{id}/categories | - | | `{categories:[{name,displayName,categoryType,items:[{name,displayName,filter,id,type,categoryType}]}]}` | **2022E-shape** (category contents differ) |
| GET | /v2/assets/{id}/owners | creator / group manager | `limit`, `cursor` | paged owners; non-creator gets 403 code 2 | **2022E-shape** for the error (exact message) |
| POST | /v1/inventory-privacy | session | `{inventoryPrivacy: "AllUsers"|"NoOne"}` | echo | reconstructed |

Purchase rules (server-side): the charged price is the server's current price, and `expectedPrice` must match it or the
request gets code 2. Code 1 is off sale, expired or sold out; 4 is Premium-only without an active membership; 5 is
already owned (HTTP 409); 6 is insufficient Robux; 7 is sold out during the stock race. One copy per user is enforced
by a unique index. Concurrent duplicates roll back without charging. The debit is a conditional UPDATE, and limited
stock decrements atomically and assigns serials. Creators get `Economy:CreatorShare` (default 0.7, reconstructed),
paid to the user or to group funds. A user buying their own item gets no payout.

### Robux
| GET | /v1/users/{id}/currency | self | `{robux}` | **2022E-shape** |
|---|---|---|---|---|
| GET | /v2/users/{id}/transactions?transactionType=Purchase/Sale/CurrencyPurchase/PremiumStipend/GroupPayout/Adjustment | self | paged | reconstructed |
| GET | /v2/users/{id}/transaction-totals?timeFrame=Day/Week/Month/Year | self | totals | reconstructed |

### Notifications
| Method | Path | Auth | Response | Verification |
|---|---|---|---|---|
| GET | /v2/stream-notifications/unread-count | session | `{unreadNotifications,statusMessage}` | **2022E-shape** |
| GET | /v2/stream-notifications/get-recent?limit&cursor&unreadOnly | session | paged `{id,category,created,isRead,actor,group,item,amount}` | reconstructed |
| POST | /v2/stream-notifications/clear-unread | session | `{statusMessage,marked}` | reconstructed |
| POST | /v2/stream-notifications/{id}/read | session (own only; others' ids 404) | `{id,isRead}` | reconstructed |

Categories and the events that create them: FriendRequestReceived and FriendRequestAccepted (friends), GroupJoinRequestReceived
(to the owner) and GroupJoinRequestAccepted (groups), ItemSold (to the creator or group owner), and PremiumStarted,
PremiumStipend and PremiumExpired. Each notification is written in the same DB transaction as its event.

### Premium (no payment processing)
| Method | Path | Auth | Response | Verification |
|---|---|---|---|---|
| GET | /v1/users/{id}/validate-membership | - | bare `true`/`false` | reconstructed |
| GET | /v1/users/{id}/subscriptions | self | `{subscriptionProductModel:{premiumFeatureId,robuxStipendAmount,renewal,expiration,created,currentPeriodStart,renewalEnabled,isLapsed}}` or null | reconstructed |
| POST | /v1/users/{id}/subscriptions/cancel-renewal | self | `{renewalEnabled:false}` | reconstructed |

Tiers 450/1000/2200 come from the dated 2024 Premium screenshot (`reference/supplied/screenshots/image (26).webp`).
Memberships are granted with the operator command `--grant-premium <userId> <tier>`. The first period's stipend is paid on
grant, and later periods by `PremiumRenewalWorker` (every `Premium:RenewalIntervalMinutes`, idempotent per period). A
cancelled renewal lapses at period end. The one-month period and the stipend timing are reconstructed.

### Moderation
| GET / POST | /v1/not-approved, /v1/not-approved/reactivate | session | notice for the affected user only | reconstructed |
|---|---|---|---|---|

### Operator commands (shell, not HTTP)
`dotnet run --project src/Rbx.Api -- --seed-dev | --grant-premium <userId> <tier> | --import-items <file.json>`.
`--import-items` takes item metadata only (name, assetTypeId, description, creatorType, creatorTargetId, isForSale,
priceRobux, premiumOnly, totalQuantity, offSaleAt), validated and inserted in one transaction. No asset files or images
are created or stored. Thumbnails and rendering wait for a later phase.

## Schema
EF Core migrations in `src/Rbx.Api/Data/Migrations` (InitialSchema, CatalogInventoryNotificationsPremium; verified to build a
fresh database from scratch). Tables: users, sessions, friend_requests, friendships (pair stored once, A<B), follows,
groups, group_roles, group_members, group_join_requests, group_wall_posts, transactions (append-only),
moderation_actions, catalog_items, user_assets (unique user+item, unique item+serial), notifications,
premium_memberships (tier check 450/1000/2200). The unused `users.PremiumTier` column from v1 was dropped: membership state
lives only in premium_memberships, so there is one source of truth. Check constraints: non-negative Robux and funds, role rank 0-255, no self friendship/follow.
Every user, group and transaction row has `Source` (User | DevFixture), keeping dev fixtures apart from real data.

## Not included (out of phase / no evidence)
Rendering and thumbnails, game joining, Studio, the develop/create page, asset file upload/delivery, avatar wearing,
trading/resale, payment processing, and staff/CS tooling (excluded).
