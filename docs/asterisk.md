# Asterisk / FreePBX → TaxiDispatch

`src/TaxiDispatch.PbxBridge` connects to the Asterisk Manager Interface (AMI). It reports every incoming call to the
API, so the phone of the dispatcher it rings for shows a pop-up. When that dispatcher picks up, their call center
opens the new-order form for the caller.

```
caller → FreePBX ─AMI (TCP 5038)→ PbxBridge ─HTTPS + X-Api-Key→ API ─SignalR→ dispatcher screen
```

## 1. Give each dispatcher an extension

Go to Admin → Users and set the **Phone extension** (for example `101`). It must match the extension number in
FreePBX. A call shows up on the screens of the users whose extensions ring. If none of the ringing extensions belongs
to a user, every dispatcher sees the call.

## 2. Create an AMI user on FreePBX

Add this to `/etc/asterisk/manager_custom.conf` on the FreePBX box (or use *Settings → Asterisk Manager Users* in the
GUI):

```ini
[taxidispatch]
secret = <long random password>
deny = 0.0.0.0/0.0.0.0
permit = <IP of the machine running the bridge>/255.255.255.255
read = call,agent
write = system
writetimeout = 5000
```

Then run `fwconsole reload`, or `asterisk -rx "manager reload"`. The bridge only needs to read `call` and `agent`
events. It never places or changes calls.

Make sure the firewall lets the bridge machine reach TCP 5038. Keep 5038 closed to the internet.

## 3. Run the bridge

With Docker, on the same machine as the API:

```bash
AMI_HOST=192.168.1.10 AMI_SECRET=... PBX_API_KEY=... docker compose --profile pbx up -d --build
```

Without Docker, set these in `src/TaxiDispatch.PbxBridge/appsettings.json`, user secrets or environment variables, then
run `dotnet run --project src/TaxiDispatch.PbxBridge`:

| Setting | Meaning |
|---|---|
| `Ami:Host`, `Ami:Port` | FreePBX address and AMI port (5038) |
| `Ami:User`, `Ami:Secret` | The AMI user from step 2 |
| `Ami:InboundContexts` | Dialplan contexts of outside calls. FreePBX uses `from-trunk`, `from-pstn` and `from-did-direct`. Add yours if inbound routes use a custom context. |
| `Ami:DebounceMs` | How long to wait (300 ms) for the first extensions to ring before the call is reported |
| `Api:BaseUrl` | TaxiDispatch API, for example `https://taxi.example.com` |
| `Api:Key` | The same value as the API's `Pbx:ApiKey` |

## How events are mapped

| AMI event | API call |
|---|---|
| `Newchannel` in an inbound context (first channel of the call) | `POST /api/calls/incoming` `{phone, extensions}`, sent after the debounce |
| `DialBegin` (an extension rings) | Added to `extensions`. If the call was already reported: `POST /api/calls/{id}/ringing` |
| `BridgeEnter` / `AgentConnect` of an extension | `POST /api/calls/{id}/answered` `{extension}`. That dispatcher's order form opens. |
| `Hangup` of the caller's channel | `POST /api/calls/{id}/end` `{isSuccessful: answered}` |

Channels are grouped by `Linkedid`. Ring groups and queues work too: queue members ring through `Local/101@from-queue`
channels, and the bridge reads the extension from those.

## Checking it

- Bridge log: `Connected to Asterisk AMI at …`, then one line per call: `Call … from … → call 123, ringing 101,102`.
- If the log says `AMI login failed`, the user, secret or permit line is wrong.
- If calls are not detected, the inbound context is not in `Ami:InboundContexts`. Run `asterisk -rx "core show channels
  verbose"` during a call to see the context.
- You can test the API side without a phone system:

```bash
curl -X POST http://localhost:8080/api/calls/incoming -H "X-Api-Key: dev-pbx-key" -H "Content-Type: application/json" \
  -d '{"phone":"041123456","extensions":["101"]}'
curl -X POST http://localhost:8080/api/calls/<id>/answered -H "X-Api-Key: dev-pbx-key" -H "Content-Type: application/json" \
  -d '{"extension":"101"}'
```
