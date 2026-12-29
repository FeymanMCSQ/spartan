# Spartan Windows MVP acceptance report

**Lockdown is not certified.** The earlier build failed independent-browser, repeated-termination and recovery-command checks. See [LOCKDOWN.md](LOCKDOWN.md) for each failure, retests and the threat model. A passing hidden-desktop test covers only the specific behavior observed.

The source archive includes browser and native tests. Two browser tests use local pages to check setup sign-in clicks, scripted clicks and external links. The native sign-in check opened and closed a separate regular Chrome window for each service and verified that its Spartan pane reopened with the same profile path. No credentials were entered. Native checks use a separate Win32 desktop without making it the active input desktop. Tests did not register startup, send prompts or reboot the host.

| Gate | Result | Evidence and remaining work |
| --- | --- | --- |
| G1 ChatGPT | UNVERIFIED | The live site rendered controls in a hosted Chrome window. Sign-in, sending a message, history, upload and session reuse still require a user account. |
| G2 Gemini | UNVERIFIED | The live site rendered controls in its own hosted Chrome window. The same account checks remain. |
| G3 PDFs | PASS | Imported a two-page PDF, assigned a collection, rendered a page, found text on page two, reopened at the saved page and removed the library copy. Native WebView2 also loaded the library. |
| G4 Whiteboard | PASS | Browser tests covered drawing, erasing, legacy ink, named boards, saved settings, undo and redo across reloads, opening a saved version as a copy, fitting off-screen ink, toolbar layout at split widths and retry after a simulated write failure. Synthetic pen events verified pressure and pen-button erasing. Physical pen feel remains unchecked. |
| G5 Workspaces | PASS | Native checks loaded all four panes, showed both local panes at once, resized the split layout and returned to a single selected pane. Mouse dragging the divider needs a visual check. |
| G6 Temporary chat | UNVERIFIED | Live inspection found one matching icon on each site. Fixture tests passed for dynamic controls, shortcuts and SPA route blocking. Authenticated interaction with both sites inside Spartan remains untested. |
| G7 External navigation and tabs | PASS | In each hosted Chrome instance a direct outside document request returned ERR_BLOCKED_BY_CLIENT, window.open was blocked and a newly created browser target was closed. Tests also rejected spoofed hosts, URL schemes and temporary routes. This covers the tested paths only. |
| G8 Application switching | UNVERIFIED | Baseline independent Chrome test failed. Retest minimized its window on the isolated desktop. Physical switching, Start, Task Manager, alternate browsers and multiple displays remain open. |
| G9 Restart during focus | PASS | Baseline failed after repeated closure. The latest isolated test terminated its study UI five times. Each time a visible replacement appeared on that desktop with the same session and deadline. |
| G10 Windows restart | UNVERIFIED | A fresh supervisor read the stored deadline. Task Scheduler built a user-scoped definition with an end boundary. Registration, real reboot and sign-in timing were excluded. |
| G11 Automatic restoration | UNVERIFIED | The short session expired and the supervisor removed its state. Actual restoration of input to the normal desktop requires the VM test. |
| G12 Emergency recovery | UNVERIFIED | Bare recovery previously ended the session. The revised command opened an independent prompt and retained the deadline. The delay and code checks passed separately. Real hotkey, typed confirmation and desktop restoration still need testing. |
| G13 Reversible installation | UNVERIFIED | Portable folder produced. A full install, focus, removal and registry check on a clean disposable machine remains outstanding. |

## Reproducible manual checks

Use a disposable Windows 11 x64 VM with a snapshot and access to its console. Run the automated checks first. Use the Debug session duration described in README.md for the initial desktop checks. Test the release's fixed duration separately. Do not attempt kiosk tests on a regular work desktop until recovery succeeds in isolation.

1. **Recovery first.** Use a 60-second run. Hold Ctrl+Alt+Shift+F12 for three seconds. Confirm the session remains active until you wait 20 seconds, enter the displayed code and choose Return to Windows. Repeat with Emergency. Then repeat with no interaction and check automatic return at zero. Confirm no Spartan study processes or enabled resume entries remain.
2. **Windows controls.** Start unrelated applications outside Spartan before focus. Check Alt+Tab, Win+Tab, Alt+F4, the Windows key, multiple displays, lock and unlock, and Ctrl+Alt+Delete. Confirm normal application switching cannot reveal the original apps. The Windows security screen must remain available. End only the study UI process in the VM and verify the replacement retains its deadline.
3. **Restart.** Use a 5-minute debug run. Record the UTC deadline and inspect the current user's Spartan study resume task or explicitly accepted Spartan-Dev-Resume fallback. Reboot, sign into the same account, measure any gap before focus returns and verify the same end time. Repeat with the session expiring during downtime. Verify cleanup of the deadline file and startup entry after expiry and next launch.
4. **Service accounts.** Sign into each site with a test account through the dedicated Chrome window. Send a harmless test message, attach a nonsensitive file, reload, restart and reopen from history. Confirm ordinary chats persist. Try the temporary chat toolbar, keyboard command, menus, alternate UI language and direct temporary routes. Try external and middle clicks, file and URL drops, new tabs, settings and developer shortcuts. Check upload dialogs and provider challenges.
5. **Portable removal.** Extract to a fresh folder. Run, import a sample file, draw with a physical pen, drag the splitter and relaunch. Finish focus or recover. Remove the extracted and test data folders. Confirm no startup value, tasks, services, policies or browser extensions remain and the sample original is unchanged.

## Test record

The ChatGPT control observed in the browser used an accessible name of “Temporary chat” and an SVG use reference containing `icon-incognito`. Gemini used “Turn on temporary chat”, a `temp-chat-button` wrapper and the `gemini_chat_temp` icon. The controls were inspected without activating temporary mode. The test suite exercises matching DOM fixtures. Google also [documents the Gemini control beside New chat](https://support.google.com/gemini/answer/13275745?hl=en-GB).

Earlier development runs exposed an asset-staging error, a PDF.js cleanup API mismatch and a child exit-code reporting error. These were corrected before the passing runs. One PowerShell invocation also reported a nonzero host exit after printing successful checks. An independent repeat printed native exit code 0 and exited successfully.
