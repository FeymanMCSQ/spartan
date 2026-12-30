# Spartan for Windows 11

A portable x64 study workspace. The release uses a fixed 50-minute session. See [ACCEPTANCE.md](ACCEPTANCE.md) for the checks completed and the remaining Windows and account tests.

**First use** — Try the workspaces outside focus first. Test actual focus, sign-in resume and recovery in a disposable Windows 11 VM before using focus on your regular computer. The automated Windows checks ran on a separate, non-visible desktop. They did not switch a person's input desktop or reboot Windows.

## Install and open

1. Use Windows 11 x64, [Google Chrome](https://www.google.com/chrome/) and the [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). .NET is bundled. No admin rights are needed to launch Spartan.
2. Extract the entire portable ZIP to a stable local folder such as `Documents\Spartan`. Keep the files together. Start `Spartan.exe` as your regular user. This is an unsigned local build.
3. Before focus, select **ChatGPT** and click **Sign in** beside **Split** on the top toolbar. The site's usual sign-in buttons also request a separate Chrome window. Choose **Continue with Google** in that window and complete sign-in yourself. Once you see your account, close all windows for that Spartan profile. The pane reloads automatically. Repeat for **Gemini**. If the site button does not respond, use the toolbar button. Check your account and history in both panes before starting focus. Debug and release have separate profiles.
4. The two sites have their own persistent Chrome profiles. They use the normal websites and the plans of the accounts you select. Spartan does not read your usual Chrome profile, copy cookies or use paid AI APIs. Sign-in windows are unrestricted during setup. If a provider refuses sign-in, stop there. A provider challenge or organization policy may prevent use.

### Desktop and Start menu shortcuts

Run `.\Install-SpartanShortcuts.ps1` in PowerShell from the extracted package or a published source checkout. Press the Windows key and type **Spartan**, or double-click **Spartan** on your desktop. This opens the 50-minute app. The timer waits for **Start focus** and confirmation.

From the source checkout, add `-IncludeTest` to also create **Spartan Test - 5 minutes** in Start. It uses the existing Debug launcher and separate test profile. Rebuilding in place keeps the shortcuts working. If you move the folder, delete the old shortcuts and run the script again.

### If Gemini keeps spinning

After about 45 seconds without a change in reply text while Gemini shows its Stop control, Spartan offers **Keep waiting**. **Copy prompt** copies the visible prompt text only when clicked. Images and attachments are excluded. When the chat has its own URL and the composer appears empty, **Reload chat…** asks you to confirm before reloading that same page. Save anything important first. Gemini may not have saved your latest message or partial reply. The warning disappears when text resumes. It depends on Gemini's current web controls and may miss changes to their layout.

Normal Gemini sessions use a private, event-driven input channel for focus and setup sign-in. Chrome's full runtime event feed and network tracing remain off for Gemini unless you launch with `--network-timing`. The existing navigation and popup restrictions still apply.

Save any draft and use the square Stop button. Reopen the conversation from history and check for an answer before retrying. During setup, **Gemini → Sign in** opens the same Spartan profile in a regular Chrome window for comparison. Close that window to return. Spartan never resends a prompt automatically.

For an optional network timing check, close Spartan and launch `.\out\Spartan\Spartan.exe --network-timing` from the project folder. Reproduce the delay in setup, then close the app. Check `chat-timing.log` or `gemini-timing.log` under `%LOCALAPPDATA%\Spartan`. The log includes UTC time, local request numbers, request categories, HTTP status, protocol, timing and a voice availability check that leaves the microphone off. It omits URLs, headers, tokens and bodies. Launch normally to leave tracing off.

For Gemini, use a fresh chat and click Send. Compare `ui send` with the next `session POST XHR` and the bursts of `session GET XHR` data on a connection that may predate the click. An HTTP 200 for the POST alone doesn't tell you when the answer arrived. The observer samples for a new response with visible text (`ui answer`) and the next animation frame (`ui paint`). These are approximate. A chunk may carry housekeeping traffic, and a canceled GET after the answer can be normal. Check `ui hidden` and `ui frame-gap` for backgrounding or scheduling gaps over 500 ms. The trace can miss other processes or changes to Gemini's controls. Each pane stops logging after 4,000 entries.

### If ChatGPT keeps asking for human verification

For the five-minute build, close Spartan and run `ChatGPT setup - 5 minutes.cmd`. For the 50-minute build, run `.\out\Spartan\Spartan.exe --chatgpt-setup` from the project folder. This opens regular Chrome first with the matching Spartan profile. It does not start the timer. Choose **Show Chrome** to restore a minimized sign-in window. If the process exits before a window appears, choose **Retry Chrome**.

Before focus, choose **Verify in Chrome** on the stalled pane, or select ChatGPT and click **Verify** or **Sign in** on the toolbar. Complete verification yourself in the regular Chrome window. Wait for the message box, then close that window. Spartan reuses its dedicated profile and reloads the pane. It never solves a challenge or imports your usual Chrome cookies.

Close any Spartan sign-in windows and let the workspaces finish opening. **Start focus** goes to the timer confirmation even if Spartan cannot identify ChatGPT’s message box. If the confirmation mentions verification and you need ChatGPT, choose **Cancel** and use **Verify** before starting. Regular Chrome is available only during setup. If verification keeps looping in regular Chrome, see [OpenAI's sign-in troubleshooting guide](https://help.openai.com/en/articles/7426629-why-cant-i-log-in-to-chatgpt).

## Study

- **PDFs** opens the local library. Import one or more documents. Type a collection name beside a title, leave the field to save and select a collection to filter. Click a title to open. Use the page number, arrows, zoom and Fit. Press Ctrl+F in the reader, enter a phrase and press Enter. Use ↑ and ↓ for matches. Remove deletes only the imported copy.
- **Split** opens two workspaces side by side. Drag the divider to resize them. To replace one side, click its workspace button on the toolbar, then click the workspace you want there. **Single** keeps the selected pane.
- For speech, select **ChatGPT** or **Gemini** on the toolbar, then tap **Voice** once beside **Snip**. This focuses that pane and activates the site's voice control. Gemini may offer only microphone dictation. Use the site's controls to mute or stop. Audio goes to the selected service under your existing permissions. Spartan never grants access or records audio itself.
- If **Voice** reports missing permission, use **Sign in** before focus to review Microphone in Chrome's site controls for that profile. The five-minute and 50-minute profiles are separate. Close the Chrome window and try again. If a site changes its controls or offers no voice feature, the toolbar may be unable to start it.
- Click the ChatGPT or Gemini message box before typing or pressing **Ctrl+V**. Clicking the editor returns Windows keyboard focus to its Chrome pane, including after switching sides. Snips provide both PNG and bitmap clipboard formats. A provider can still require sign-in for image uploads.
- **Snip** captures a rectangle within the visible workspace. Click it and drag across the problem, then paste with **Ctrl+V** in the chat box. During focus, **Win+Shift+S** and **Print Screen** also start Snip. Press **Esc** or right-click to cancel. The screenshot replaces your clipboard contents when you finish the selection.
- For a file attachment, hold **Ctrl** when releasing the drag to also save a PNG in `%USERPROFILE%\Downloads\Spartan`. Choose **Downloads → Spartan** in the focus attachment picker. The files remain there after the session. Spartan never submits them automatically.
- **Whiteboard** accepts a mouse or pressure-sensitive pen. Right-drag or choose Eraser to remove whole strokes. Use Pan, the middle button, touch or Space-drag to move. Scroll to zoom, click the percentage to return to the origin or choose **Fit** to see all your work. **Grid** toggles a dotted background.
- Click **+ Page** below the canvas to append a fresh page. Use the arrows, page menu or **Page Up** and **Page Down** to switch. Existing drawings open as page 1 on each board. **Fit** frames all the work on the current page before a snip.
- Click the **board name** at the upper left to switch, rename or create boards, or delete the current page. Each board remembers the last page you used. Every page saves its own ink, pen width, grid, pan, zoom and up to 150 undo and redo steps. Use Ctrl+Z and Ctrl+Y. Wait for **Saved** before closing. If **Unsaved** appears, free up storage and use **Retry** while the pane is still open.
- Choose **Save version** in the board name menu to keep a snapshot of all pages. **Open copy** restores it as a separate editable board. Versions share local storage with the board and are removed if you delete Spartan’s data. The five-minute and production builds store their boards separately.
- Save drafts before starting. **Start focus** asks for confirmation, closes setup and reopens the chosen layout on a separate Windows desktop. Pages reload and unsent text may be lost. Wait for the desktop to change. AI conversation URLs, the last PDF page and the drawing are saved locally. Use the provider's ordinary file attachment button for uploads. Files you choose to send go to the provider.
- Import PDFs before focus. During focus the PDF library has no Windows file picker. AI file attachment uses a local document selector for common document, image and media types under Documents, Desktop and Downloads. It skips shortcuts, reparse points, hidden and system files. Cloud placeholders and some custom site upload flows may be unavailable.
- The UTC deadline includes sleep and restart time. Stay signed into the same Windows account, keep the executable in place and allow session resume. At expiry, Spartan requests a return to the original Windows desktop and closes the study window. Actual reboot and input restoration still require VM validation.

## Emergency recovery

**Testing only** — If the start prompt mentions **Exit test**, click the red **Exit test** button beside **Split** or **Single** to end focus immediately. Save your work first. This triggers normal session cleanup without a delay or code. The separate **Emergency** button still opens the recovery prompt.

1. Choose **Emergency**. Wait **20 seconds** for a new six-digit code, type the displayed number and select **Return to Windows**. To keep studying, close the prompt.
2. If the toolbar is unresponsive, hold **Ctrl + Alt + Shift + F12** together for three seconds. This requests the same prompt in an independent process. Use the Fn key if needed.
3. If necessary use the Windows secure screen with Ctrl+Alt+Delete. From Task Manager's **Run new task**, if available, run the full quoted path to `Spartan.exe` followed by ` --recover`. The same command works from a PowerShell prompt in the extracted folder as `.\Spartan.exe --recover`. During focus this requests recovery and still requires the wait and code. Outside a session it cleans up stale state. Windows security controls remain enabled.
4. If both processes are unavailable, sign out using the Windows secure screen. This may lose unsaved work. Wait until the original deadline before signing back in if needed. With Windows back on its normal desktop, run the recovery command to remove stale state. Debug builds keep separate state and require their own executable.

## Remove or back up

After focus ends, close Spartan and its sign-in windows. Run `.\Spartan.exe --recover` if a session ended abnormally. Remove the extracted program folder to uninstall. No Windows service, machine policy or browser extension is installed. Keep `%LOCALAPPDATA%\Spartan` if you want your data. Removing that folder permanently deletes Spartan's local PDF copies, whiteboard, profile sign-ins, layout and diagnostic log. It does not delete the original PDFs or conversations stored by the providers. Back up this folder only while Spartan and its profiles are closed. Treat it as private.

Spartan requests one visible [Task Scheduler logon task](https://learn.microsoft.com/windows/win32/taskschd/logon-trigger-example--scripting-) named `Spartan study resume <ID>` for your current interactive account at ordinary privilege. Its trigger ends at the deadline and requests automatic deletion one minute later. If registration fails, a separate confirmation offers the per-user `Spartan-Resume` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. Cancel to decline. Finish recovery from the same folder before moving it. The fallback entry is removed when the session ends. Debug uses `Spartan-Dev` and `Spartan-Dev-Resume`.

## Scope and limitations

- This is voluntary study enforcement. Signing into another account, changing the clock, disabling startup, tampering with files or using emergency recovery can end or bypass restrictions. Windows may delay running a [per-user Run entry](https://learn.microsoft.com/windows/win32/setupapi/run-and-runonce-registry-keys) after sign-in. There can be a gap before Spartan resumes. The app has no pre-login control.
- See [LOCKDOWN.md](LOCKDOWN.md) for the threat model, baseline failures, retests and VM procedure. The study desktop is separate from your normal desktop. A secondary process minimizes recognized independent browser windows there. A Windows Job Object groups each study shell with its own child processes for crash cleanup. Desktop switching, physical keyboards, multiple displays and reboot behavior require live validation.
- An invalid deadline, clock rollback before the start, lost supervisor or recovery process, startup timeout or three consecutive failures before UI readiness favor desktop access. After the UI becomes ready, later closures have no fixed retry limit. For failures check `errors.log` in the data folder. There is no remote logging.
- Site interfaces can change. Chrome app windows are hosted using Win32 window parenting. A private debugging pipe restricts top-level pages and closes additional page targets. A scoped keyboard filter suppresses browser shortcuts while Spartan is foreground. Site scripts hide temporary chat by label, icon and structure and intercept clicks, shortcuts and same-document routes. Neither this nor native window cropping guarantees future Chrome or site behavior. Downloads, external citations, third-party login popups, cloud file pickers and some embedded tools may be unavailable in study panes. The navigation allowlist is not a network firewall.
- PDF search uses embedded text, with approximate highlighting. Scans need OCR elsewhere. Password-protected files and complex layouts may fail. Imported documents and ink use local WebView2 IndexedDB storage. Large files may exceed memory or storage quota.

## Build and test from source

Use Windows x64 with the .NET 9 SDK, Node.js 22.13+ or 24+, Chrome and WebView2. Run these commands from the source folder.

```powershell
npm.cmd ci --ignore-scripts --omit=optional
dotnet restore Spartan.csproj -r win-x64
dotnet build Spartan.csproj -c Debug --no-restore
npm.cmd test
$exe = '.\bin\Debug\net9.0-windows\win-x64\Spartan.exe'
$check = Start-Process -FilePath $exe -ArgumentList '--check' -WindowStyle Hidden -PassThru
$check.WaitForExit()
$check.ExitCode
Get-Content .\bin\Debug\net9.0-windows\win-x64\checks.txt
$inputTest = Start-Process -FilePath $exe -ArgumentList '--check-input' -WindowStyle Hidden -PassThru
$inputTest.WaitForExit()
$inputTest.ExitCode
Get-Content .\bin\Debug\net9.0-windows\win-x64\checks.txt
$login = Start-Process -FilePath $exe -ArgumentList '--check-signin' -WindowStyle Hidden -PassThru
$login.WaitForExit()
$login.ExitCode
Get-Content .\bin\Debug\net9.0-windows\win-x64\checks.txt
$sites = Start-Process -FilePath $exe -ArgumentList '--check-focus-sites' -WindowStyle Hidden -PassThru
$sites.WaitForExit()
$sites.ExitCode
Get-Content .\bin\Debug\net9.0-windows\win-x64\checks.txt
$guard = Start-Process -FilePath $exe -ArgumentList '--check-lockdown' -WindowStyle Hidden -PassThru
$guard.WaitForExit()
$guard.ExitCode
Get-Content .\bin\Debug\net9.0-windows\win-x64\lockdown.txt
.\package.ps1
```

The native checks contact the two real sites with disposable Chrome profiles. No credentials or messages are supplied. They run on a hidden Win32 desktop with input switching and startup registration excluded. The Node suite uses headless Chrome and local fixtures. The packaging script publishes the self-contained build and writes the portable and source ZIPs under `out`.

The `--check-input` check clicks two blank test editors on a hidden desktop and checks Windows focus and character entry. It leaves the clipboard untouched. The `--check-focus-sites` check opens both sites in setup and reuses those disposable profiles under the focus supervisor. It reports host startup and page timing separately and checks visibility, controls and animation frames while switching between the AI and PDF panes.

For a five-minute focus test **in a disposable VM**, run `Test Spartan - 5 minutes.cmd` and verify **05:00** before choosing **Start focus**. The launcher compares the timestamps of `Spartan.dll` in the local Debug build and `out\Spartan-Test` and opens the newer build. Pass `--show-build` to print the chosen path without opening Spartan. Refresh both copies with `dotnet publish Spartan.csproj -c Debug --no-restore -o out\Spartan-Test` after closing Spartan. The release executable uses 50 minutes.

Debug builds include **Exit test** by default. For a 50-minute test with the same button, use `.\package.ps1 -TestExit` and launch `out\Spartan\Spartan.exe`. This also replaces the portable ZIP with a test build. Run `.\package.ps1` without the switch to rebuild both the 50-minute app and ZIP without the button. To omit it in Debug too, publish with `-p:SpartanTestExit=false`.

Run the Debug executable with `--check-test-exit` to exercise just the two test durations on hidden desktops. Read `test-exit.txt` beside the executable for separate results on button response, supervisor shutdown, session cleanup and relaunch.

## Implementation choices

[Safe Exam Browser's kiosk modes](https://github.com/SafeExamBrowser/seb-win-refactoring/blob/master/SafeExamBrowser.Settings/Security/KioskMode.cs) include a separate desktop. Spartan uses the [Windows desktop API](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-createdesktopw) directly to keep this reversible and avoid installing an exam service or stopping Explorer. The main shell, countdown supervisor and emergency responder run as separate processes from the same executable.

[Google's sign-in guidance](https://support.google.com/accounts/answer/7675428?hl=en) and [Microsoft's WebView2 guidance](https://learn.microsoft.com/microsoft-edge/webview2/concepts/browser-features) explain the reason for dedicated Chrome profiles. WebView2 serves only local study pages. PDF.js handles PDF rendering and text extraction. The canvas uses perfect-freehand for pressure-sensitive stroke outlines. Both libraries are bundled locally.
# spartan
