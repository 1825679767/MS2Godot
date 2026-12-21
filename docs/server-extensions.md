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
| 2 | Smoother other players: more position updates, client blending | Fork sends the extra updates; client blends | Retail update rate and movement |
| 3 | Own movement prediction with server correction | Client predicts; fork sends corrections only to capable clients | Retail movement sends, no corrections |
| 4 | Lag-compensated hits | Fork rewinds positions by the client's measured latency | Hits judged at server time |
| 5 | Session resume (~60 s hold, rejoin into the field) | Fork holds the session; client rejoins with a resume token | Retail reconnect path |
| 6 | Compressed and delta packets | Both: a compressed packet is an extension command wrapping normal packets | Plain packets |
| 7 | Seamless channel switch | Fork moves the session; client keeps the field loaded | Retail channel change with loading screen |
| 8 | Modern login: TLS, tokens, password never in a game packet, optional 2FA | Fork (login server); client | Retail ResponseLogin |
| 9 | Balance tables at login | Fork sends its tables; client uses them over its own data | Client data tables |

Notes for the later items:

- **Login (bit 8).** The bits are agreed before any login packet. Once bit 8 is agreed on the login connection, the next bytes on
  the socket are a TLS client hello from our client, and the fork answers in TLS; the password then goes in an extension command
  inside TLS, never in ResponseLogin. A server without bit 8 gets the retail login. A token from the TLS login replaces the
  password on later connections.
- **Session resume (bit 5)** sits beside the retail reconnect (ReconnectionOptions, which the server can already turn on). The
  extension carries the resume token; without it the retail path stays.
- **Compression (bit 6)** must be agreed before the first compressed packet: the fork only compresses after it has read the
  request block, which comes before any game packet.
- **Balance tables (bit 9).** The client checks a table version so a stock server or an older fork leaves the client's data alone.

## Logout (bit 1, reserved)

There is no logout countdown today on any side: the original client's character select (UISystemMenuDialog::OnSelectCharacter
@0x141b14600) only sends RequestQuit, the exit box is a plain confirmation, and both the fork and upstream answer RequestQuit at
once. So instant logout in safe zones is already how every map works, and this step adds no code. The fork does not add a wait in
combat areas either: that would change gameplay from the original. Bit 1 stays reserved for logout rules; nothing sends or reads it
yet. Should a server ever enforce a wait, it delays its own answer for every client, and the client never skips it.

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
