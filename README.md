# KDG Gold Scanner

Local network scanner for Windows and Linux. Version 1.36.1, 12 languages.

Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD, Cyprus. https://kdggold.com/

Project lead: Dmitry Kalinichenko

The Windows program is digitally signed by KDG GOLD & SILVER COIN PARTNERS LTD through Microsoft Artifact Signing. The certificate was issued by Microsoft after verifying the company.

Licensed under the Apache License 2.0, see LICENSE and NOTICE.

## What it recognises

- Devices on cable and Wi-Fi, Bluetooth devices (4,076 manufacturer IDs) and everything connected to USB on this computer (the Windows version also recognises 2,191 wireless receivers).
- For network devices: 54,750 MAC vendor prefixes and about 1,270 rules that identify the type, brand and model (831 patterns from Home Assistant and Rapid7 Recog, plus 441 Apple model codes).
- A device is identified by up to 10 criteria: MAC prefix, network name, mDNS services, open ports, web page title, login prompt, web server, SSH banner, DHCP request (Windows version) and the model a HomeKit device reports.
- In the device table, what the scanner knows for certain is shown as a fact, and a guess has a question mark, for example "Printer?". In the Windows version, click the question mark to confirm it or give another answer.
- Wi-Fi tab (from 1.35): a table of all networks in range with the Wi-Fi version (802.11b to Wi-Fi 7), band, channel, channel width, signal, security, channel load and number of connected devices, where the access point reports them. What it does not report stays empty.
- Device card (from 1.36): click the blue link in a row, and the bottom of the window shows everything the scanner knows about that device, Wi-Fi network, Bluetooth or USB device.
- USB tab (from 1.36): the USB version of each device and the speed it runs at now. If it can do better, the scanner says so, for example "5 Gbit/s, but capable of 10 Gbit/s".
- Bluetooth version of a device, where it can be read, and of this computer's own adapter.
- iPhone and iPad (Windows version): right click, "Find the model via Bluetooth...". The scanner asks nearby iPhones and iPads for their model, only when you choose this, and you confirm which one it is.
- Shared device database (Windows version, from 1.33): if you name a device yourself, you can choose to share the answer. It is added after people from several different networks give the same answer and we check it. Help, "Update the shared device database" downloads the checked database; the file is signed by KDG.

What is sent when you share an answer: exactly the rows shown in the window (type, brand, model, the first half of the MAC address, ports, services, program version). Not sent: the full MAC address, addresses in your network, device names, your own names and comments. Like any website, the server sees your internet address, and the hosting keeps a technical log of requests. The answer stores only a short network fingerprint, to count answers from different networks. Sharing is off unless you press Send each time. The Linux version does not have the shared database yet.

## Download

Files are on the [Releases](https://github.com/MBCY65/KDG-Gold-Scanner/releases) page. Download the program only from there.

- Windows 10 and 11: `KDG_Gold_Scanner_<version>.zip`. Unpack and run, installation is optional.
- Linux, 64-bit x86-64: `KDG_Gold_Scanner_<version>_Linux.tar.xz`. Unpack and run, no administrator rights. Tested on Ubuntu 26.04 LTS.

How to check a download:

- Windows: the program is digitally signed. Right click `KDG_Gold_Scanner.exe`, Properties, Digital Signatures: the signer must be KDG GOLD & SILVER COIN PARTNERS LTD.
- The Linux program is not signed. Compare the SHA-256 of the archive with the one on the release page.

## Portable or installed (Windows)

**Portable.** Works without administrator rights, and a port in Windows Firewall can be opened only with them. So it finds all the devices, but does not see who is connecting to the network right now or who hands out addresses in it: those messages arrive at closed ports. On the other hand, it changes nothing in Windows and keeps its settings in the folder next to it, so you can carry it on a USB stick. If you no longer need it, delete the folder. If the program is started from a folder where it may not write, or from a temporary folder, it keeps the settings in your profile instead: `%APPDATA%\KDG\NetScanner`.

**Installed.** The installer runs with administrator rights: Windows asks for confirmation once. With these rights it allows the scanner to open two ports, UDP 67 and 68, while it is running. On exit the scanner closes them itself. So the installed version shows what the portable one cannot see: who is connecting to the network right now, and whether there is a second router in it that also hands out addresses. Because of such a router some devices lose the internet. After installation the program itself works with ordinary rights. Plus shortcuts and one device list for all users of the computer. To install, choose Help, "Install on this computer..." in the program.

## Uninstalling

We ourselves do not like it when programs leave tons of junk in the registry and in system files. So we paid special attention to this, first of all for ourselves: after removal, the installed version is as close to the portable one in cleanliness as we could make it.

Uninstall the scanner like any other program, in Windows Settings. It cleans up after itself. It removes:

- its files, settings and shortcuts, for all users of the computer;
- its registry entries, firewall rules and scheduled task;
- the notes Windows itself made about the scanner: launch counters, compatibility records, Prefetch files and its crash reports, if the program ever crashed.

Before uninstalling, you can save the list of devices with the names you gave them.

Only entries in the Windows event log remain, and the Windows list of background activity, which Windows clears by itself. If another user of the computer is not signed in, notes Windows made about the scanner will remain in their part of the registry.

## Source code

- `windows` - C# 5, WinForms, .NET Framework 4.8. Build: `Build.ps1`
- `linux` - .NET 10, Avalonia. Build: `build.sh`
- `SOURCE_SHA256.txt` - SHA-256 of every source file

## Ports and firewall

- The scanner opens only the ports it needs and closes them itself on exit.
- Portable (Windows) and Linux: no firewall changes, no services or scheduled tasks. The scanner never listens on TCP ports. It only opens temporary sockets to send its requests and receive the replies.
- Installed on Windows: the scanner opens two inbound ports in Windows Firewall, UDP 67 and 68, to hear which devices ask for an address and who hands addresses out. They are open for this program only and in private and domain networks only. On exit the scanner closes them. This is done by the scanner's own Windows scheduled task, running as SYSTEM, so the ports are closed even if the scanner crashes or is killed, and once more at boot.
- If that task itself is killed or the Windows Firewall service fails, the ports can stay open until the next start of the scanner or of Windows. The rules apply to the scanner file only, so without the scanner running they let nothing in.
- Uninstalling removes the task and the rules. If the firewall service is not running at that moment, the rules may stay. The Windows Application event log then says so.
- Shared folders are read only when you ask. Windows may keep that connection for a while after the scanner is closed, and programs you opened from the scanner (browser, file manager, remote desktop) stay open.

## Known limitations

We plan to address these in the next versions.

- Two networks with identical addresses, connected at once or switched within seconds: a late answer from the previous one may cause a false "two DHCP servers" warning, and an SNMP request may leave through the other network card.
- Switching to another network while shared folders are being read: a request that has already started cannot be cancelled and may finish in the new network.
- Two copies running at once: an address deleted in one copy may come back from the other, without its name.
- A list file edited by hand: some damage is not noticed.
- Installing over a portable copy: if a snapshot with the same file name already exists, it is kept and the new one is not copied. The portable files stay intact.
- Some network operations finish shortly after you press Stop, not immediately.
