# Server extensions

How MS2Godot and the Maple2 KMS fork agree on features the original client never had, without changing anything for:

- our client on a stock server (upstream GMS2 Maple2, older fork builds, other community servers);
- the original client on the fork.

Rule: a stock server never receives a byte it did not get before, and the original client never receives an opcode it does not
know. Every feature is off until both sides have said they have it.

## What each side does with unknown data (the evidence)

| Side | Extra bytes after a packet | Unknown opcode |
|---|---|---|
| Original client, server hello (CGameSocket::ProcessPacket, gamesocket.cpp:319; OnRequestVersion @0x14153ad10) | frames by the header length, reads its 17 bytes, ignores the rest | DispatchPacket @0x1415397d0 has no default case: a packet it does not know is dropped, but it is still a risk |
| MS2Godot hello (Handshake.TryParse) | any length from 19 to 1024, reads 19 bytes; true since the first build | ignored by every handler |
| Fork ResponseVersionHandler | reads version, feature level, region; no end check | PacketRouter logs and drops it |
| Upstream ResponseVersionHandler | reads version, short, locale byte; no end check | `handler?.Handle`: ignored silently |
| Other servers | unknown | unknown: so our client never sends them anything new unless they asked first |

## The handshake

1. **The server signs first.** The fork appends an offer block to its hello (the plain RequestVersion frame) after the 19 bytes every
   client reads. Stock servers never send it. The original client and every MS2Godot build already ignore bytes after the 19.
2. **The client answers only a signed hello.** When the hello carries an offer, our client appends a request block to its
   ResponseVersion. With no offer, ResponseVersion is byte for byte the same as before, so a stock server sees nothing new.
3. **The agreed set** is offer AND request, worked out on each side; no reply packet is needed. Bits a side does not know are ignored.
4. **Per connection.** The login connection and every game connection (each channel and field server) make their own hello, so
   the set is agreed again on each one. A feature reads the set of the connection it runs on.
5. **New packets** use one extension opcode, 0x7E00, in both directions (no KMS or GMS2 opcode table comes near it), with a
   command byte first. The server sends it only on a connection whose agreed set holds the feature; the client sends it only on the
   same condition. Unknown commands are dropped by both sides.

Block layout (both directions, little endian):

```
u32 magic 0x5845324D ("M2EX")
u16 block version (1)
u16 n, then n bytes of capability bits (bit i = byte i/8, bit i%8)
```

A reader that finds fewer bytes than the header, another magic, block version 0, or bits running past the end treats the
connection as having no extensions. A longer bit array than the reader knows is fine. A later block version keeps this start and
may add fields after the bits, which older readers skip.

The fork has a switch (SERVER_EXTENSIONS=false) that leaves the hello at 19 bytes.

## Capability bits

| Bit | Feature | Owner | Fallback with the bit off |
|---|---|---|---|
| 0 | Channel load: busy / normal / quiet in the channel lists | Fork counts the characters per channel; client draws | Channel rows read as today |
| 1 | Logout rules (reserved, see below) | Fork | Logout as today |
| 2 | Smoother other players: a movement record goes out when it is made, not up to 100 ms later (see below) | Client sends the early copy and plays it; fork passes it on to capable clients | Retail sends and movement |
| 3 | Own movement correction by the server (reserved, see below) | Fork | Retail movement sends, no corrections |
| 4 | Lag-compensated hits (reserved with command 8, not built, see below) | Fork | Hits judged at server time |
| 5 | Session resume (~60 s hold, rejoin into the field, see below) | Fork holds the session; client rejoins with a proof from a key exchange | Retail reconnect path |
| 6 | Smaller packets: the server's packets come as one compressed stream (see below) | Fork compresses; client unpacks | Plain packets |
| 7 | Seamless channel switch (see below) | Fork moves the session; client keeps the field loaded | Retail channel change with loading screen |
| 8 | Login by HTTPS ticket: the password goes to an https address, never into a game packet | Fork (web server, World, login server); client | Retail ResponseLogin with the password |
| 9 | Balance tables at login | Fork sends its tables; client uses them over its own data | Client data tables |
| 10 | Design Lab scripts: the server sends the owner a project's stored script | Fork sends it; client shows it in the script editor | The editor says it does not show the stored script and asks before a save replaces it |

Extension commands (the byte after opcode 0x7E00) are given out the same way, one owner each:

| Command | Feature |
|---|---|
| 1 | Channel load (bit 0) |
| 2 | Login by HTTPS ticket (bit 8) |
| 3 | Design Lab scripts (bit 10) |
| 4 | Smoother other players (bit 2) |
| 5 | Session resume (bit 5) |
| 6 | Balance tables (bit 9) |
| 7 | Seamless channel switch (bit 7) |
| 8 | Lag-compensated hits (bit 4) |
| 9 | Smaller packets (bit 6) |

## Login by HTTPS ticket (bit 8)

The game socket stays plain: there is no TLS on it. The password goes over HTTPS to the server's web endpoint, which gives back a
one-use ticket, and only the ticket goes into the login packet.

- Offer: the login server offers bit 8 on login connections only, and only when it has an https address for tickets
  (fork: `LOGIN_TICKET_URL`). Game connections never offer it.
- Server to client: extension command 2, `unicode string url`, sent right after ResponseVersion and before RequestLogin, only on a
  connection that agreed on bit 8. The client takes it only then, and only an `https:` address.
- The client answers RequestLogin by posting `{"version": 1, "id": <the login id as it would go into ResponseLogin>,
  "password": ...}` (JSON) to the address, with .NET's HttpClient: the system's certificate store and its default checks,
  nothing overridden. `version` is the highest answer version the client reads (none means 1). The client does not follow
  redirects (a redirect would post the password again, to an address the login server did not send: it is a refusal with its
  status), reads answers up to 64 KB and waits up to 15 s.
- The address's host need not be the login server's host. The login server that sends it would get the password in the retail
  form if it offered nothing, so an address elsewhere tells it nothing it could not have, and a server reached by IP address
  usually has its certificate on a domain name. The game socket is plain, so someone on the path can still drop bit 8 and get
  the password form; closing that needs the client to remember, per server, that it offered the web login (or game TLS), which
  is later work.
- The answer is a versioned object with a status: `{"version": 1, "status": "ok", "ticket": ..., "account": ...}`, or
  `{"version": 1, "status": "refused", "code": n, "message": ...}` with the login server's own refusal code (3 for a wrong
  password or an id that cannot log in, the same answer either way). The client ignores fields it does not know, and takes a
  status it does not know, a missing version or an ok without a ticket as a refusal (LoginResult 16, error 200). A server never
  answers with a status the request's version does not have. Rate limits and a missing ticket service stay plain HTTP 429/503.
- The ticket goes into the retail ticket form of ResponseLogin (WriteLoginB, classobject.cpp:147): `u8 type, unicode ticket` in
  the id's place, `unicode ""` in the hardware id's (the password's) place, `i16 login type, i32 0, 16 bytes machine id, i32
  machine value, i32 client value`, no language. On a GMS2 profile it goes into the launcher ticket form with the account. Each
  login connection (the server list one and the character list one) gets its own ticket.
- Tickets on the fork: `m2t.` and 32 random bytes in base64url, bound to the account, good for one login within 60 s. Failed
  tries are limited per id from one address, per id overall and per address (HTTP 429). A bad, used or expired ticket gets LoginResult 16 (the passport notice).
  `PASSWORD_LOGIN=false` refuses the password form, so only tickets log in; it is on by default for the original client.
- Failures are refused logins with the existing notices, and the password is never sent in their place: a refusal code from the
  endpoint is that LoginResult; an HTTP error or redirect, a TLS failure, a timeout, an answer without a ticket or over 64 KB, a
  non-https address or an offer without an address is LoginResult 16 with the HTTP status (0 for none) as its error number; a connection the network
  refuses is the login's connect error box with its socket error.
- A server without bit 8 (every stock server) gets the retail password form, byte for byte. The launcher ticket (`--ticket`) is
  unchanged.
- Not in this step: a launcher web page. Planned on the same answer, each as a later version:
  - **Two-factor codes (optional per account).** The answer can be `"status": "code-needed"` with an opaque `challenge`; the
    client asks for the code with the retail text-input dialog (no native window) and posts `{"version", "challenge", "code"}`
    to the same address, which answers like the first post. A request of a version without it gets `refused` with a message
    when the account needs a code.
  - **TLS on the game connection.** An `ok` answer can add `"game": {"tls": true, "fingerprints": [...]}`: the game servers
    use TLS and these are their certificate fingerprints. A client that does not read it ignores the field and stays plain.

## Session resume (bit 5)

A player whose connection breaks comes back in the same field, at the same place, without the login screen, and the players
around them saw them stand still. It is the original client's own reconnect (ReconnectionOptions, Reconnect 0x05, 0x07, 0x08)
plus a proof of who comes back. Offered on game connections only, and not at all when the server's hold time is 0.

**Wire** (extension command 5; everything else is a retail packet):

- Server to client: 64 bytes, a P-256 public key made for this session (X, then Y, 32 bytes each, big endian). Sent once, with
  the ReconnectionOptions and the reconnect context after the entry into the server.
- Client to server, 64 bytes: the client's own public key, the answer to the server's. The first one counts. Without it, or
  with bytes that are no point of the curve, the server does not hold the session.
- Client to server, no body: "I am leaving". Sent when the player closes the game or logs out, so no hold starts.
- Both sides then have the secret `K = SHA-256("M2EX resume secret" || Z || server key || client key)`, where `Z` is the X
  coordinate of the shared point (32 bytes, big endian) and the texts are ASCII without an end mark.
- The client's Reconnect request ends with 32 more bytes when it has the secret: `HMAC-SHA-256(K, "M2EX resume request" ||
  u32 receive IV || u32 send IV || i64 account || i64 character || i32 packet sequence)`, little endian. The IVs are the first
  two of the new connection's hello, in its order; the rest are the request's own fields. A resumed connection must agree on
  the same bits as the lost one.
- A taken resume is answered with the retransmit request 0x08, the Reconnect result, then the server's missed
  packets by number. The client sends 0x07, its own unacknowledged packets by number, then 0x08.

**Rules:**

- The secret never goes over the connection and neither side logs it, so reading the connection does not give the session away,
  and a request copied from it does not work on another connection. The keys belong to one session (account, character and
  channel) and end with it. The server compares in constant time. Every refusal looks the same (session ended), leads to the
  ordinary login and changes nothing for the held session.
- Only a lost connection is held. A logout, a kick, a ban, a duplicate login, a channel or server move and a server stop are not.
- The character is saved at the loss as always, and again when the hold runs out. A normal login during a hold ends it, saves,
  then logs in: there is one live copy at any time.
- A held character stands idle in the field. Damage, death, buffs, dungeon and match timers go on, so pulling the plug saves
  nobody. An open trade is cancelled at the loss.
- The missed packets are kept up to 2 MB; past that the hold ends and the player logs in as today. Movement and other packets
  that only the newest matters of are folded while held.

**What the client keeps and what is sent again.** The client keeps the field, the actors, the windows, buffs and cooldowns as they
are; the missed packets bring them up to date in order, so nothing is cleared and nothing flashes. A cut during a loading
screen is taken up the same way: the field entry packets are among the missed ones.

**During the gap** the reconnect notice is up with its Cancel. The player's input, the windows' clicks and an open message box wait
(the box of the window's close button still answers), and a request made anyway is dropped, not queued: no buy, trade or item move can
happen twice. A request sent just before the cut and not acknowledged goes out again once, under its old number. When the
hold time is over today's disconnect notice comes up; when the server refuses, the login screen says the session ended.

**Without the bit** nothing of this is on the wire and a lost connection reads as today.

## Seamless channel switch (bit 7)

A player who changes the channel on an open field keeps the world on screen: no loading screen, and the camera, the map, the own
character and the open windows stay. The other players, npcs, drops and objects of the old channel go, those of the new one come,
and what the map's triggers, objects and lights had become goes back to what the new channel says. It is the retail channel
change with three small packets added; every one of its rules and packets stays.

**Wire** (extension command 7, game connections only):

- Client to server: `i16 channel, i32 map id`, the map the client has loaded, right before its Channel request. It counts for the
  next Channel request only, whatever becomes of it, and only when that names the same channel. Any other length is ignored.
- The server the player leaves to the client: `i32 map id`, right before GameToGame: this move keeps the field.
- The server the player comes to: `i32 map id`, right before RequestFieldEnter: the entry is that map, on the same spot.

The client keeps its field only with both words, and both name the map it has loaded.

**Trigger meshes.** A server that offers this bit also fills the second byte of a trigger mesh record (Trigger, types 2 and 3) as
the original did: 0 until the map's script runs `set_mesh_animation`, then what the script asked for, in every record of that
mesh and in the states of a field entry. The client starts and stops the mesh's own animation by it from the first record on.
Servers without the bit may send the map's `MinimapInVisible` there, as the community servers do; the client then lets every
mesh run until a record differs from the map's value, which only the original's flag does.

**Rules of the server:**

- An open field only: field type 0, no instance, no home, no dungeon, no room.
- A character that is alive, at the request and when it is handed over.
- The spot and the facing are the server's own, never the client's. The new channel puts the character there and nowhere else.
- At the earliest 5 seconds after the character came into the field. The loading screen is what slows a player who goes from
  channel to channel for a boss or a chest; without one this does.
- The character is saved and handed over exactly as in every channel change, and the checks of the change (combat, death, full or
  unknown channel) are the retail ones. A "no" to the ask is a retail channel change, never a refusal.

**Rules of the client.** It looks three times: before it asks, when the old server sends the move, and when the new server's entry
comes. It keeps the field only while all of this holds; anything else is a loading screen:

- The field is an open one, loaded and answered, with nothing in it that cannot be put back: no placed cubes, no destroyed lift, no
  gravity or light set by the server, no camera or cut scene of a trigger.
- The own character is alive and stands, walks, jumps, falls or lands: no ride, seat, instrument, fishing rod, carried thing or
  running interaction, no skill being cast.
- No photo mode, observer view, minigame, popup menu or message box, and only windows of the own character are open.

From the request on, a line on the screen says that the channel is being changed (the client's own text for it), until the new
channel has the character or the change is refused. From the move to the new server's own entry of the character the input is
held. If that server's entry has not come 3 seconds after the move, or the connection fails, the field is torn down and the
loading screen comes, late but as always. The same happens when the new server's entry came but the character itself
(FieldAddUser) did not within 5 seconds: the client loads the field and answers the entry a second time, which the server drops
when it has the first answer. What the server sends for the field in between is kept and applied to the loaded field. The
character stays where it stands when the new server's place is within 150 units of it, else it is put there.

**What goes and what stays.** Everything a channel change resets is reset: other players, npcs, pets, drops, field buffs,
trigger states and effects, field properties, interact objects, a ride, an instrument, fishing, furniture in use, a carried
thing, an open trade, shop or npc window, the weather and the camera effects of the old channel, the minimap's marks, and own
magics still in flight. The own character looks for its floor again, since it may have stood on something of the old channel.
The old channel's layers are freed, and the new channel's first npcs and players are built, a few milliseconds in each frame.
The server sends the new channel's state as in every entry. The windows that belong to the player (bag, character, skills, map,
chat, party, guild) stay open.

**Failures.** While the new server is not there yet the old picture stays and takes no input. If the new server does not say the
word, names another map, or cannot be reached at once, the loading screen comes up and the change goes on as the retail one, with
its retries and messages.

**Without the bit** nothing of this is on the wire and the channel change is the retail one with its loading screen.

## Balance tables (bit 9)

The client shows many numbers from its own data files that the server decides: experience, prices, costs, limits. When a server
owner changes them, the windows and tooltips would be wrong. With this bit the server names the numbers it uses, and the client
lays them over its own. Nothing changes in what the server accepts or does.

**Wire** (extension command 6, game connections):

- Server to client, kind byte 0, then 32 bytes: the SHA-256 of the set (its raw bytes). Sent once at the end of the entry into
  the server and into each channel.
- Client to server, no body: "I do not have this set". Not sent when the client uses it already or has it in its cache.
- Server to client, kind byte 1, `i32` size of the set, `i32` size deflated, the deflated bytes. At most once per connection, and
  only after the hash.

**The set:**

- `u8` version (1); a count, then per text its key and value; a count, then per section `u8` id, its row count and its rows.
- A row is its key, its field count and its fields. Counts are varints, keys and fields zigzag varints, a text is its byte
  count and UTF-8. Rows are sorted by key, so the same numbers always have the same hash.
- The texts are constants by their key in `table/constants.xml`, and the auto action prices: key `autoaction/<content>/<id>`,
  value `minutes,merets,mesos`.
- A constant that is one of a numbered list (`MesoMarketProductUnit0`, `1`, ...) can have a text `count/<list>` beside it, key
  `count/MesoMarketProductUnit`: how many the server has. The client then leaves out its own ones from that number on, so a
  server can have fewer than the data files. Without the text the client keeps them.
- A client skips sections it does not know and fields after the ones it reads. A new field goes to the end of a row; anything
  else needs a new version, which an older client refuses as a whole.

| Section | Key | Fields |
|---|---|---|
| 2 NextExp | level | experience to the next level |
| 3 PetExp | pet level | experience per rarity from 1 |
| 4 PetEvolution | pet item level | evolution points per rarity from 1 |
| 5 Gemstone | gem | next gem, each ingredient's count |
| 6 Lapenshard | lapenshard | lapenshards needed, mesos, then each ingredient the server takes: its tag (the client's number, `ItemTagMap.ToClient` on our server) and count |
| 7 Recipe | recipe | level, mastery, mesos, mastery reward, high and normal rate limits, count and amounts of the ingredients, count and amounts of the rewards |
| 9 VipGoods | premium goods | hours, price, sale price, red merets only, buy limit (-1: the server has none) |
| 10 Dungeon | dungeon room | rewards, sub rewards, experience, experience rate (float bits), mesos, seconds, users from and to, gear score, level, revivals, cooldown value |
| 11 GuildBuff | skill * 1000 + level | guild level, price, upgrade price, minutes, cooldown minutes |
| 12 GuildHouse | rank * 1000 + theme | guild level, upgrade price, theme price |
| 13 GuildNpc | type * 1000 + level | guild level, house level, upgrade price |
| 14 GuildProperty | guild level | experience, funds at most, donations at most |
| 15 Factor | type * 1000 + key: type 3 an equipment's sell price by rarity, 5 a quest's mesos by quest type | factor (float bits), 1 for one the server's tables do not have |

**Rules:**

- Only numbers. The client takes the constants of its own list only (`BalanceRules` in `src/Ms2.Formats/World`), and no rows its own
  data does not have (it has no name, icon or model for them), but for the experience of further levels up to 999.
- A constant or a row with a number the client cannot hold is left out, and the client keeps its own: below 0 (but for a buy limit of
  -1), too large for its type, a factor that is no number, a 0 for `AdventureLevelLvUpExp` and `BothHandGearScorePenaltyDiv`, which
  divide, or a 0 for `MaxChatLength`, which would lift the limit of the chat boxes.
- A new constant needs a line in both lists: the server's and the client's. An older client leaves it out.
- At most 256 KB deflated and 1 MB raw. A set that is larger, does not read or has another hash is refused with one warning in
  the log, and the client shows its data files' numbers.
- The client keeps the last 16 sets under `user://balance`, each under its hash, and checks the hash again when it reads one. The
  game data is never written.
- The numbers belong to the connected server: they go when a login starts and when a game connection does not agree on the bit.
- Not in the set, since packets carry them already: enchant rates and costs, shop prices, and the experience and meso rates. Not
  in it for its size: skill and buff values, item option ranges and each item's own sell price. Not in it because no window shows
  them: drop rates.

**Without the bit** nothing of this is on the wire and the client shows its data files' numbers, as the original does.

## Design Lab scripts (bit 10)

The Ugd answers carry only a project's script size. Without this message the client knows a stored script only when it saved it
itself, so after a restart the script editor could not show it.

- Server to client only: extension command 3, `i64 project id, i32 project version, u16 byte count, UTF-8 bytes` (65535 bytes at
  most, the size limit of a saved script). No client packet: the request is the Ugd Load, Save or List that exists already.
- It goes **before** the Ugd answer it belongs to, so the client has the script when the answer names the project: before the Ok
  answer of a Load; before the Ok answer of a Save that carried no script (the server stored the script its room holds); and
  before a List answer while the room holds a project whose version this connection was not sent yet (the player came into a lab
  that has a project loaded).
- Only to the owner in their own Design Lab room, and only an own project of the account. A played published entry never sends
  its script, also not the player's own.
- An empty script in a Save: on a connection with bit 10 it is a wanted erase (the client asked the player). On one without it
  the server keeps the stored script, saves the cubes, answers Ok and says so in a chat line: clients before this bit sent an
  empty box over a script they never showed. To clear a script there, save one that holds only a comment.
- Client on a server without bit 10: the editor's text is kept for each project id; for a stored script it has not seen the box
  says so with its size, a save of typed text over it asks first, and an unchanged box sends nothing.

## Smaller packets (bit 6, PacketCompression)

On a slow or mobile line the packets of a map entry and of a crowded town arrive sooner. Everything above the connection reads the same
packets in the same order as without the bit.

- Server to client only: extension command 9, then `varint size of the plain bytes, deflated bytes`. The plain bytes are one or more
  packets, each `varint length, packet` with its opcode first. A varint has 7 bits a byte, low ones first, the top bit set on all but
  the last byte.
- The deflated bytes of all frames of a connection are one raw deflate stream, so a frame can point back to what earlier frames said;
  that is most of the gain. Each frame ends with a sync flush, and the `00 00 FF FF` every such flush ends with is left out: the
  reader puts it back. A new connection (a channel or field server, a resumed session) starts a new stream.
- The packet is made before the retail cipher, which runs over it like over any packet. The original client and a connection without the
  bit get the retail frames, byte for byte.
- The server puts into one frame what already waits to be sent, up to about 64 KB, and never waits for more. Plain packets may come
  between the frames at any time: a packet of a few bytes alone, one longer than a frame may be, and everything before the login.
- Offered on game connections only. What the client sends is small and stays plain, so the server never unpacks anything.
- Never compressed: packets with a secret (LoginToGame, GameToGame, GameToLogin, NewsNotification, Reconnect, extension command 5). The length of a
  compressed text tells how much of it the stream has seen, and other players' chat is in the same stream.
- Limits: a frame's plain size is 1 to 1,048,576 bytes and is checked before anything is unpacked. A size outside that, fewer bytes than
  the size, more behind them, or packet lengths that do not fit end the connection: the stream cannot go on. So does a frame with far
  more deflated bytes than its size can need (over 1.25 times the size and 64 bytes), before they are copied. With session resume
  (bit 5) the client comes back on a new connection and no longer asks for bit 6: the resume sends the same packets again, and a frame
  that broke once could break every connection. The log says so. Without bit 5 that is a lost connection as today.
- When the server cannot compress it logs it and goes on with plain packets on that connection.
- The packet counts of the retail Ping and of the session resume count the packets in a frame, never the frame.

Measured on recordings of the original servers (KMS2 and GMS2, server to client): 21 to 25 % of the bytes are left when packets
due within 5 ms share a frame, 29 to 38 % when each has its own; a map entry shrinks to about a quarter. On a running fork
server 27 % were left in a town, 32 % in a fight and 16 % from the login to the first field. Differences between packets instead
of whole ones ("delta packets") gained nothing on top of the shared stream, so there are none.

## Logout (bit 1, reserved)

There is no logout countdown today on any side: the original client's character select (UISystemMenuDialog::OnSelectCharacter
@0x141b14600) only sends RequestQuit, the exit box is a plain confirmation, and both the fork and upstream answer RequestQuit at
once. So instant logout in safe zones is already how every map works, and this step adds no code. The fork does not add a wait in
combat areas either: that would change gameplay from the original. Bit 1 stays reserved for logout rules; nothing sends or reads it
yet. Should a server ever enforce a wait, it delays its own answer for every client, and the client never skips it.

## Smoother other players (bit 2, RemoteMotion)

The original client makes a movement record when something changes (a jump, a turn in the air, a swim stroke, a dash, a ladder) and
sends it when the next one replaces it or after 100 ms, so the others see each of these at least 100 ms late. Walking makes a record
every frame, and those already go out a frame later. With bit 2 the record's early copy goes out on the frame after it was made.
UserSync and RideSync stay exactly as they are, so a client or a server without the bit loses nothing.

- Client to server: extension command 4, `bool ride, u8 sync number, the StateSync record in the connection's layout, i32 server
  tick`. One copy per record at most, none for a record that already went out (walking, gliding, pushing) and none for a player
  standing idle, so the extra traffic is about 0.5 to 2 packets per second while jumping or swimming and 0 while walking or standing.
- Server to client: extension command 4, `bool ride, i32 object id, the record`. The server passes the copy on in the order of the
  player's other movement packets, only to players of the same field whose connection agreed on bit 2, and not to its sender. A copy
  with an old sync number, a record it would not pass on in UserSync, one its movement check would refuse, or one over the player's
  limit (20 a second, 10 at once) is dropped: the record itself follows and decides. The copy changes nothing on the server: the
  player's position there comes from UserSync alone.
- The receiving client plays the copy like any record. When the record itself comes it differs only in its time, so just the time is
  read; any other record is played as always. A copy the player's state did not take (it is in a hit) does not count as played.
- Blending: on every server, with or without the bit, the client holds other players' records back by a small buffer that follows the
  measured jitter (0 ms on an even connection, 20 to 250 ms on an uneven one, never more than 250 ms), and a correction up to 150
  units is eased out over about a tenth of a second. A larger one, a warp, a portal, a seat or a new field is shown at once, never as a move.
- A stall longer than 250 ms (a lost packet on a far connection: the game's connection is TCP, so everything behind it waits too)
  still shows as a pause and a catch-up.

## Own movement correction (bit 3, reserved)

Own movement is already predicted: the client moves its player at once and tells the server where it went. A correction would need a
server that works out the move itself and finds a small difference. The fork does not: it has no ground, jump or swim physics for
players, and only checks that a position is not more than 1,800 units (at walking speed 350 a second) from one of a second before.
Whatever fails that check is far off, so there is nothing small to ease out, and a player put back that far has to be shown there at once.

Measured on a fork that puts players back (`MS2_MOVE_CHECKS=enforce`): walking, turning and jumping on foot, 40 s each at 0 ms, at
200 ms with 12 ms jitter, the same with 2 % loss, and at 300 ms with 40 ms jitter and 6 % loss. No position was refused and the
player was never put back. A second run over the same conditions with a mount and four glides had no fast move either (a mount's
moves are only logged, never refused). The delay does not move the player away from the server's position, since the server's
position is the client's own, only later. So this step adds no code: bit 3 stays reserved, nothing sends or reads it. It becomes
useful once the server simulates player movement.

## Lag-compensated hits (bit 4, command 8): not built

The attacker's client already picks who it hit and names them in the target packet (Skill 1 1). The fork checks each one: the
attack, the hit count, the kind of target, the line of sight, and that the target stands inside the attack's area grown by 150 on
every side when the packet comes. So a hit is lost to the link only when its target leaves the area by more than 150 within the
round trip. Counted on recordings of the original servers, by where the target was that much later:

| Case | 50 ms | 150 ms | 250 ms | 350 ms |
|---|---|---|---|---|
| Monsters, area hits (18,714 hits, GMS2) | 0.10 % | 0.26 to 0.40 % | 0.57 to 0.69 % | 0.78 to 0.99 % |
| Monsters, arrow hits (2,010, GMS2), upper bound | 0.25 % | 1.1 % | 1.6 % | 2.4 % |
| Monsters, all hits (4,193, KMS2), upper bound | 0 % | 0.05 % | 0.17 % | 0.50 % |
| Splash areas, which the server searches without the 150 (estimate) | 0.3 % | 0.8 % | 1.4 % | 1.9 % |
| Players who always move (estimate) | 0.4 % | 1.3 % | 2.8 % | 4.3 % |

An upper bound counts every target that moved more than 150. The recordings hold no hit on a player: that row puts recorded
movement of other players on the monster hits. The area check of the count was a copy of the fork's rule with an assumed body
size, and nothing was measured on a live link.

A rewind would need a history of every actor's places and one more value to defend against abuse, for about 1 hit in 150 at
250 ms. Against players it would take dodges away: who is 150 out of the area within 250 ms is mostly dashing, and is already out on
their own screen. So this step adds no code: bit 4 and command 8 stay reserved, nothing sends or reads them.

## Channel load (bit 0)

- Client to server: extension command 1, no body, sent on the game connection when the channel list changes, when the system
  menu opens and when the minimap's channel list opens. At most one answer per second per connection; the server waits at most
  500 ms for the World's counts and sends nothing when they are late.
- Server to client: extension command 1, `u16 count`, then per channel `i16 channel, u8 load percent` (characters on the channel
  over its capacity, 0 to 100). The login server also sends it after the server list of the server list login, not after the
  list at the return to the character list. The client takes it only on a connection that agreed on bit 0.
- The minimap movie's channel list closes on each rebuild; the rebuild for a load answer opens it again when the player had it
  open, so the words appear in the list the player opened.
- The client shows a word after the channel in the open list: quiet below 34 %, normal below 67 %, busy from 67 %. A channel the
  answer leaves out, or no answer at all, keeps today's label. The word goes in the row's dropdown label; the minimap movie keeps
  the row label as it is, the system menu movie builds its row label from the dropdown label, so there the picked channel shows
  the word too.
- The login server list shows no word: its movie (uiserverlistdialog buildChannelList) takes only each row's id and writes
  "CH." and the number itself into a 60 px list, so a word there would need the movie changed. The load the login server sends
  is kept and shown by the in-game lists until the game server's first answer.
