# KDG Gold Scanner

Local network scanner for Windows and Linux. Version 1.32.0, 12 languages.

Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD, Cyprus. https://kdggold.com/

Project lead: Dmitry Kalinichenko

The Windows program is signed with a certificate issued by Microsoft after verifying the company.

Licensed under the Apache License 2.0, see LICENSE and NOTICE.

## Download

Files are on the [Releases](https://github.com/MBCY65/KDG-Gold-Scanner/releases) page. Download the program only from there.

- Windows 10 and 11: `KDG_Gold_Scanner_<version>.zip`. Unpack and run, installation is optional.
- Linux, 64-bit x86-64: `KDG_Gold_Scanner_<version>_Linux.tar.xz`. Unpack and run, no administrator rights. Tested on Ubuntu 26.04 LTS.

How to check a download:

- Windows: the program is digitally signed. The publisher is KDG GOLD & SILVER COIN PARTNERS LTD, and the certificate was issued by Microsoft after verifying the company. Right click `KDG_Gold_Scanner.exe`, Properties, Digital Signatures: the signer must be KDG GOLD & SILVER COIN PARTNERS LTD.
- The Linux program is not signed. Compare the SHA-256 of the archive with the one on the release page.

## Source code

- `windows` - C# 5, WinForms, .NET Framework 4.8. Build: `Build.ps1`
- `linux` - .NET 10, Avalonia. Build: `build.sh`
- `SOURCE_SHA256.txt` - SHA-256 of every source file

## Ports and firewall

- Portable (Windows) and Linux: no firewall changes, no services or scheduled tasks. The scanner never listens on TCP ports. It only opens temporary sockets to send its requests and receive the replies.
- Installed on Windows: two inbound firewall rules, UDP 67 and 68, for this program only and for private and domain networks only. They exist disabled. A Windows scheduled task, running as SYSTEM, enables them while the scanner is listening for DHCP and disables them when it exits, crashes or is killed, and again at boot.
- If that task itself is killed or the Windows Firewall service fails, the rules can stay enabled until the next start of the scanner or of Windows. The rules apply to the scanner file only, so without the scanner running they let nothing in.
- Uninstalling removes the task and the rules. If the firewall service is not running at that moment, the rules may stay. The Windows Application event log then says so.
- Shared folders are read only when you ask. Windows may keep that connection for a while after the scanner is closed, and programs you opened from the scanner (browser, file manager, remote desktop) stay open.

## Known limitations of 1.32.0

We plan to address these in 1.32.1.

- Switching to another network while shared folders are being read: folder checks that have already started may continue for a short time at the same address in the new network.
- Two networks with identical addresses, connected at once or switched within seconds: a late answer from the previous one may cause a false "two DHCP servers" warning, and on Linux an SNMP request may leave through the other network card.
- Comparing with a snapshot made before 1.32.0: if you changed the list of ports, a port may be shown as newly opened.
- Windows, `/scan` for a network behind a router: a device without a visible MAC address and host name gets the saved name of its IP address.
- Two copies running at once, or a list file damaged by hand: a deleted address may come back, and some damage is not noticed.
- Installing over a portable copy: if its settings cannot be copied, the installer does not report it. The portable files stay intact.
- Setup expects that no other firewall rules or scheduled tasks use the scanner's own names.
- Some network operations finish shortly after you press Stop, not immediately.
