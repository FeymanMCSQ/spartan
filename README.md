# Spartan for Windows 11

A portable x64 study workspace. The release uses a fixed 50-minute session. See [ACCEPTANCE.md](ACCEPTANCE.md) for the checks completed and the remaining Windows and account tests.

**First use** — Try the workspaces outside focus first. Test actual focus, sign-in resume and recovery in a disposable Windows 11 VM before using focus on your regular computer. The automated Windows checks ran on a separate, non-visible desktop. They did not switch a person's input desktop or reboot Windows.

## Install and open

1. Use Windows 11 x64, [Google Chrome](https://www.google.com/chrome/) and the [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). .NET is bundled. No admin rights are needed to launch Spartan.
2. Extract the entire portable ZIP to a stable local folder such as `Documents\Spartan`. Keep the files together. Start `Spartan.exe` as your regular user. This is an unsigned local build.
3. Before focus, select **ChatGPT** and click **Sign in** beside **Split** on the top toolbar. The site's usual sign-in buttons also request a separate Chrome window. Choose **Continue with Google** in that window and complete sign-in yourself. Once you see your account, close all windows for that Spartan profile. The pane reloads automatically. Repeat for **Gemini**. If the site button does not respond, use the toolbar button. Check your account and history in both panes before starting focus. Debug and release have separate profiles.
4. The two sites have their own persistent Chrome profiles. They use the normal websites and the plans of the accounts you select. Spartan does not read your usual Chrome profile, copy cookies or use paid AI APIs. Sign-in windows are unrestricted during setup. If a provider refuses sign-in, stop there. A provider challenge or organization policy may prevent use.

## Study

- **PDFs** opens the local library. Import one or more documents. Type a collection name beside a title, leave the field to save and select a collection to filter. Click a title to open. Use the page number, arrows, zoom and Fit. Press Ctrl+F in the reader, enter a phrase and press Enter. Use ↑ and ↓ for matches. Remove deletes only the imported copy.
- **Split** opens two workspaces side by side. Drag the divider to resize them. To replace one side, click its workspace button on the toolbar, then click the workspace you want there. **Single** keeps the selected pane.
- **Whiteboard** accepts a mouse or pressure-sensitive pen. Right-drag or choose Eraser to remove whole strokes. Use Pan, the middle button, touch or Space-drag to move. Scroll to zoom, click the percentage to return to the origin or choose **Fit** to see all your work. **Grid** toggles a dotted background.
- Click the **board name** at the upper left to switch, rename or create boards. Your original drawing is **Board 1**. Spartan reopens your last board and saves each board’s pen width, grid, pan, zoom and up to 150 undo and redo steps. Use Ctrl+Z and Ctrl+Y. Wait for **Saved** before closing. If **Unsaved** appears, free up storage and use **Retry** while the pane is still open.
- Choose **Save version** in the board name menu to keep a snapshot. **Open copy** restores it as a separate editable board. Versions share local storage with the board and are removed if you delete Spartan’s data. The five-minute and production builds store their boards separately.
- Save drafts before starting. **Start focus** asks for confirmation, closes setup and reopens the chosen layout on a separate Windows desktop. Pages reload and unsent text may be lost. Wait for the desktop to change. AI conversation URLs, the last PDF page and the drawing are saved locally. Use the provider's ordinary file attachment button for uploads. Files you choose to send go to the provider.
- Import PDFs before focus. During focus the PDF library has no Windows file picker. AI file attachment uses a local document selector for common document, image and media types under Documents, Desktop and Downloads. It skips shortcuts, reparse points, hidden and system files. Cloud placeholders and some custom site upload flows may be unavailable.
- The UTC deadline includes sleep and restart time. Stay signed into the same Windows account, keep the executable in place and allow session resume. At expiry, Spartan requests a return to the original Windows desktop and closes the study window. Actual reboot and input restoration still require VM validation.

## Emergency recovery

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
$login = Start-Process -FilePath $exe -ArgumentList '--check-signin' -WindowStyle Hidden -PassThru
$login.WaitForExit()
$login.ExitCode
Get-Content .\bin\Debug\net9.0-windows\win-x64\checks.txt
$guard = Start-Process -FilePath $exe -ArgumentList '--check-lockdown' -WindowStyle Hidden -PassThru
$guard.WaitForExit()
$guard.ExitCode
Get-Content .\bin\Debug\net9.0-windows\win-x64\lockdown.txt
.\package.ps1
```

The native checks contact the two real sites with disposable Chrome profiles. No credentials or messages are supplied. They run on a hidden Win32 desktop with input switching and startup registration excluded. The Node suite uses headless Chrome and local fixtures. The packaging script publishes the self-contained build and writes the portable and source ZIPs under `out`.

For an actual short focus test **only in a disposable VM**, set `$env:SPARTAN_SECONDS='60'`, launch the Debug executable with no arguments and confirm Start focus. Supported debug durations are 5 to 3000 seconds. Release ignores the variable. See the acceptance report for the remaining scenarios.

## Implementation choices

[Safe Exam Browser's kiosk modes](https://github.com/SafeExamBrowser/seb-win-refactoring/blob/master/SafeExamBrowser.Settings/Security/KioskMode.cs) include a separate desktop. Spartan uses the [Windows desktop API](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-createdesktopw) directly to keep this reversible and avoid installing an exam service or stopping Explorer. The main shell, countdown supervisor and emergency responder run as separate processes from the same executable.

[Google's sign-in guidance](https://support.google.com/accounts/answer/7675428?hl=en) and [Microsoft's WebView2 guidance](https://learn.microsoft.com/microsoft-edge/webview2/concepts/browser-features) explain the reason for dedicated Chrome profiles. WebView2 serves only local study pages. PDF.js handles PDF rendering and text extraction. The canvas uses perfect-freehand for pressure-sensitive stroke outlines. Both libraries are bundled locally.
# spartan
