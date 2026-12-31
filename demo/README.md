# The demo

One made-up firm, Zonnedauw Belastingadvies: 5 people, 10 clients, a week of work. On your computer or on a server.

```powershell
.\scripts\demo.ps1 start
```

About 2 minutes. Then open http://localhost:8090. Your own Midiora (port 8080) is not touched, but signing in to one signs
you out of the other in the same browser: use a second browser or a private window.

| Command | What it does |
|---|---|
| `.\scripts\demo.ps1 codes` | Who can sign in, the password, and everyone's code of this moment |
| `.\scripts\demo.ps1 reset` | Everything as it was, with work up to yesterday. About 1 minute. Do this shortly before each demo |
| `.\scripts\demo.ps1 stop` | Off. `start` goes on where it was |
| `.\scripts\demo.ps1 remove` | All of it gone |

After a reset, people and codes are the same. Devices you paired yourself have to be paired again.

## The demo in 5 minutes

Before: `reset`, open two browsers, sign in as Lisa in one and Mark in the other. Codes work once and for half a minute.

1. **The problem** (30 seconds). "At the end of the day, who still knows what they did between 10 and 11?"
2. **Lisa's inbox** (2 minutes). Click **‹** to the last working day.
   - "Lisa wrote nothing down. This is what Midiora suggests."
   - Rijwielhuis Tandem: *sure*, with the reason under it. Open **What you worked on**.
   - Bakkerij Korenaar: only *likely*, because of a visit to the KVK site in between. "It says when it is not certain."
   - Click **Confirm 5 sure suggestions**. "Half the day is done."
   - The 26 minutes in Excel: no client found. Choose the dossier yourself.
   - The hour in Teams: choose **Opleiding**. The other browsing: **Not work**.
3. **Privacy** (1 minute). Click **My data and privacy**. "Only Lisa sees this. Her manager sees what she confirms, nothing else. She can
   pause, and delete what was recorded."
4. **Mark approves** (1 minute). In the other browser: **Approvals**. Select some, approve. Return one with a note.
5. **The partner** (30 seconds). As Eva: **Reports → Firm overview**, then **Export**.

Asked for more? Tom has an entry that came back with a note (My time). Eva sees the audit log under Firm settings.

**Live, with the tray app** (try it first): as Lisa, **My account → My devices → Pair a device**. Type the code in the tray app, with the
address of the demo. Work for two minutes in a Word file in a folder called `1041 Bakkerij Korenaar`, and go to today in the inbox.
While paired, your real programs and window titles go to the demo: close what is private, and unpair afterwards.

## Online

Only made-up data. No firm uses it for its own work: that waits for the contract and the lawyer.

1. **A server**: at Scaleway, a DEV1-M in Amsterdam with Ubuntu 24.04 and your SSH key. In its security group, refuse everything from
   outside but ports 80 and 443, and port 22 from your own address.
2. **The address**: at the shop of your domain, an A record for `demo` with the IP address of the server.
3. **Docker on the server**, once:

   ```powershell
   ssh root@SERVER "apt-get update && apt-get install -y docker.io docker-compose-v2"
   ```
4. **Midiora on it**:

   ```powershell
   .\scripts\demo.ps1 start -Server root@SERVER -Address demo.midiora.nl
   ```

The other commands work the same with `-Server root@SERVER`. A new version: `start` again. The server gets the built program and
the files of this folder, never the source code or your `.env`.

How it is protected: HTTPS with a certificate that renews itself, one password of 20 random characters plus a second factor for everyone, the
database and Midiora unreachable from outside and without internet themselves, encrypted connections and keys, and not in search engines.
Passwords and keys are only in `demo/state/` (never in git) and in Docker on that machine.
The versions of the proxy (Caddy) and the database are in `compose.yml`.
Install the updates of the server every month: `ssh root@SERVER "apt-get update && apt-get -y upgrade"`.

## How it works

`demo.sh` does the steps, `firm.mjs` holds the firm, `fill.mjs` plays it through the normal API, signed in like everyone else. There is no
demo switch or back door in Midiora itself. The first start keeps a copy with the people and clients (`state/base.dump`); a reset puts that
back and plays the week again with new dates.
