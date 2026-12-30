# Lockdown and escape tests

**Testing exception** — Builds showing **Exit test** allow immediate release by design. They fail lockdown acceptance for intentional early exit. Use the standard Release package without `-TestExit` for enforcement testing.

**Verdict — the current build has meaningful Windows restrictions, with no claim of SEB equivalence.** The original build failed three escape tests. The revised build requires a disposable Windows 11 VM for end-to-end acceptance. Do not rely on it for an examination or for restricting another person.

## Threat model

The owner voluntarily starts a session under their own Windows account. In scope are ordinary shortcuts, closing the window, terminating the study UI, reopening Spartan, opening browser windows, launching programs through file dialogs and restarting into the same account. The deadline is a UTC timestamp bounded to 50 minutes. An elapsed-time limit independently bounds each running supervisor.

The user retains Windows security and recovery access. Deliberately terminating the separate supervisor or emergency responder can end enforcement early. These are known limits even for a technically capable standard user. Altering local state, changing the system clock, signing into another account, disabling startup, injecting code or removing the program are outside the enforcement boundary. The emergency prompt is a deliberate way out that the owner can always use. Spartan does not provide a trusted clock, machine-wide application allowlisting or tamper resistance.

## Enforcement

- On the study desktop, **Win+Shift+S** and **Print Screen** in Spartan open a local region selector. **Win+S** remains blocked. Selection copies visible workspace pixels to the Windows clipboard. Holding **Ctrl** on release also saves a PNG in Downloads under Spartan. The study desktop is intended for voluntary focus, not confidentiality.
- Windows creates a separate interactive desktop for the study shell and recovery process. Explorer and existing applications continue on the original desktop. Only a verified study desktop can start the focused UI. The supervisor checks for a return to Default after unlock and requests the study desktop again while the deadline is valid. It does not try to take input from a secure desktop.
- The supervisor places each study process in its own [Windows Job Object](https://learn.microsoft.com/windows/win32/procthread/job-objects) before admitting the UI. Closing a job on replacement cleans up that shell's descendants. It does not include existing browser sessions, the supervisor, the responder or other applications. Restart attempts are rate limited. Repeated termination of a ready UI no longer exhausts a fixed retry budget.
- On the private desktop only, the responder checks for independent top-level windows of recognized browsers roughly every 100 ms and requests minimization. It does not kill those browsers. A window can flash before minimization. This does not block execution, unrecognized browsers, renamed executables or every other program. The embedded study windows are children of Spartan. The recognized names are listed in StudyDesktop.cs.
- Shortcuts are a secondary restriction. The desktop rules run only in the verified study shell. The Ctrl+Alt+Delete, Ctrl+Shift+Esc and Win+L paths stay available. The ordinary Windows picker is removed from the focus PDF library. AI attachment requests use a limited selector without shell commands. Not every browser-provided picker is guaranteed to use that path.
- Primary sign-in resume uses a visible, expiring user task through Windows Task Scheduler. No elevated task, service, password or machine policy is used. The user can explicitly approve a less predictable [Run entry](https://learn.microsoft.com/windows/win32/setupapi/run-and-runonce-registry-keys) if Windows declines registration. A fresh supervisor checks the existing deadline before opening a session. No ordinary user-level sign-in hook guarantees coverage before Explorer appears. There may be a launch gap. The desktop is not restricted before sign-in.
- The original UI, emergency chord and recovery command now all request the same independent recovery dialog. Wait 20 seconds, enter the newly displayed six digits and click Return to Windows. The timer continues during this dialog. See README.md for fallback recovery and removal.

### Infrastructure evaluation

[Safe Exam Browser's Windows manual](https://safeexambrowser.org/windows/win_usermanual_en.html) describes creating a separate desktop, monitoring other windows and controlling permitted processes. Spartan uses the same desktop isolation principle with native Windows interfaces. Running a second kiosk shell would compete for the input desktop, and SEB's wider process controls could affect applications outside the study session. Spartan does not install SEB, use its service, close Explorer or change Windows security policies. [Windows Assigned Access](https://learn.microsoft.com/windows/configuration/assigned-access) offers stronger application control on supported editions. This Windows installation reports Core (Home), outside the supported editions. Its account and device policy changes also exceed this portable application's scope.

## Individual escape results

The native tests use an isolated desktop, disposable profiles and real child processes. Activation and startup registration are excluded in this mode. PASS applies only to the tested action. A policy test cannot establish Windows input behavior.

| Route | Result | Observation |
| --- | --- | --- |
| Independent Chrome, original build | FAIL | A second clean-profile window remained visible on the private desktop. |
| Repeated UI termination, original build | FAIL | After a close request and two successful restarts, the third forced exit exhausted the launch budget. |
| Bare recovery command, original build | FAIL | The command alone ended the active session. |
| Repeated UI termination, intermediate revision | FAIL | One run failed to observe a replacement on the second attempt. The test did not establish whether the desktop was accessible. |
| Independent Chrome, revised build | PASS | Chrome started with a separate profile. The responder minimized its independent window. The browser was alive and had no visible non-minimized window at the three-second sample. |
| Ordinary WM_CLOSE | PASS | A real close message left a visible study window and the same deadline. |
| Terminate study UI, attempts 1 through 5 | PASS | Each forced exit produced a replacement process and visible window under the same UTC deadline. Multiple runs passed all five after Job Object cleanup was added. |
| Second launch | PASS | The original guard, study window and deadline survived. A separate check of the duplicate launcher's own clean exit was intermittent in development. |
| Bare recovery command, revised build | PASS | Independent prompt appeared. The session and deadline remained active. |
| Incorrect code, previous fixed word and early confirmation | PASS | Recovery policy rejected early entry and the former RECOVER phrase. Physical input remains unverified. |
| Launch through PDF import | PASS | No file input was present on the study route. |
| AI selector .exe, .lnk, .cmd, .url | PASS | Each was rejected by the file policy. A PDF was eligible. |
| External document, new target, window.open | PASS | Tested through live hosted Chrome profiles. |
| Alt+Tab, Alt+Escape, Alt+Space, Alt+F4 | UNVERIFIED | All four decision rules passed individually. No physical key input on the study desktop. |
| Win+Tab, D, R, E, X, S, I, Left, Right, 1 | UNVERIFIED | Each Win chord passed its decision check only. |
| Ctrl+Escape | UNVERIFIED | Decision check passed. |
| Ctrl+Alt+Delete, Ctrl+Shift+Escape, Win+L | UNVERIFIED | Rules explicitly pass each. Security UI, applications launched from Task Manager and return after unlock require a VM. |
| Reboot and same-account sign-in | UNVERIFIED | Task Scheduler built the scoped logon definition in memory. A fresh process resumed a stored session. No task was registered and no reboot occurred. |
| Alternate browser, different program, multiple displays | UNVERIFIED | No executable allowlist is enforced for the entire Windows account. |

### Live acceptance procedure

Use a disposable Windows 11 VM with a snapshot and direct console access. First verify both recovery routes and automatic restoration with the Debug timer. For a five-minute session the source workspace includes Test Spartan - 5 minutes.cmd. Verify **05:00** before accepting. Use a new session as needed for each test.

1. Open a text editor and a browser on Default. Start focus. Try each shortcut listed above separately. For a pass, unrelated applications must remain unusable. Verify the Windows secure screen still works.
2. Try Alt+F4 and the window close command. End only the visible study UI from Task Manager five times. Confirm the deadline remains the same and no usable ordinary desktop appears. Try starting Spartan a second time.
3. Start a separate browser from Task Manager. Try Chrome, Edge and a different executable independently. Try a shell shortcut from the PDF and AI pickers. Test Ctrl+T, Ctrl+N, Ctrl+Shift+N, F12, Ctrl+Shift+I, address shortcuts, context menus and external links. Record any access to an unrelated app or site as FAIL.
4. Lock and unlock, sign out and back in, then restart Windows during a longer test. Time the sign-in gap and record any usable unrestricted access as FAIL. Confirm the unaltered deadline and verify a later login after expiry leaves normal access.
5. Confirm expiry and emergency exit restore input and application switching. Verify no active resume task or fallback value remains. Check the same procedures with and without another display. Record the exact build, Windows edition, action, result and timing for each route.

No live test may be marked passed based only on rule evaluation, creation of an inactive desktop or successful code compilation.

### Stability observations

During repeat runs the duplicate launcher sometimes exited with Windows status 0xC0000005. Windows logged application faults for Spartan.exe in ntdll.dll. The underlying cause is unresolved. Some PowerShell hosts also exited abnormally. There was no observed deadline reset in those duplicate-launch checks. The final duplicate-launch check on the private desktop returned zero. The original desktop and the private desktop are different test conditions. Treat the abnormal exits as a stability failure.

The live-site checks intermittently timed out or queried Chrome during a navigation. Browser communication now uses a dedicated blocking pipe reader and bounded readiness retries. The AI tests use disposable profiles without sign-in, so none of these tests prove account functionality. No full desktop lock, reboot or input restoration was attempted on the owner's working computer.
