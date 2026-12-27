# Submit Logs

Click **Submit Logs + Save** to send diagnostics and a fresh copy of the current game together in one HTTPS request. At the main menu or while RimWorld disables saving, **Submit Logs** sends diagnostics alone. The mod only contacts [the report server](https://sca.genericproject.xyz/) when a player clicks the button.

Each report includes game and model versions, combat settings, active mod IDs and versions, combat counters and up to 12 recent error or warning summaries. The mod extracts exception types and method names from memory. It skips raw messages, local paths and Player.log. It includes the numeric Steam ID when available through [Steamworks](https://partner.steamgames.com/doc/api/ISteamUser#GetSteamID).

The game writes a temporary snapshot outside the Saves folder, including unsaved changes. Sending a report leaves existing saves and the unsaved progress warning alone. The temporary copy is removed when the request finishes or fails. If creating the save fails or it exceeds 100 MiB, the mod sends nothing.

The snapshot may contain names, custom text, colony history and other mods’ data. Do not send anyone else's private information.

Pernasua uses the reports for troubleshooting. They stay private on a US server for up to seven days. Network addresses are used temporarily to limit requests.

## Receiver

The .NET 10 service runs separately from the mod. Its only upload route is `POST /v1/reports`. It accepts a UTF-8 diagnostic report up to 64 KiB and one optional RimWorld save up to 100 MiB. The server checks the save's XML structure and never loads the game. Treat all uploads as untrusted. A client can supply any Steam ID. It cannot prove identity, ownership or permission to access data.

The receiver accepts three attempts per network address in ten minutes and four simultaneous uploads. The private inbox holds up to 256 reports or 2 GiB. The service removes expired reports on startup and every ten minutes while running. There is no public listing or file download.

Run `dotnet test Support/Tests -c Release` from the repository root to test the game client against the receiver. The [service unit and HTTPS proxy](deploy) keep the receiver on loopback with a private state directory. Only the proxy should connect to the receiver.
