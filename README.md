# KDG Gold Scanner

Local network scanner for Windows and Linux. Version 1.42.1, 14 languages. On our website it is called [KDG Gold LAN Scanner](https://www.kdggold.com/en/content/kdg-gold-scanner/): it is the same program.

KDG Gold Scanner shows what is connected to your network and what each device is: PC, phone, TV, printer, camera or NAS. What it knows for certain is shown as a fact, and a guess gets a question mark, for example "Printer?".

## What it does

- **Network map.** The scanner draws it by itself; you can give devices your own names and note the floor and room.
- **"Why am I offline?"** draws the path from your PC to the internet, shows which device the break is at when the checks prove it, and says what to do.
- **Ports of a managed switch:** which device is on which port, and at what speed (SNMP).
- **Signs of a bad cable:** damaged packets on a switch port, or 100 Mbit/s when both ends support gigabit. The cable test itself is done by the switch, and the scanner explains how to start it.
- **Brand and model from a photo of the label.** The text is read on your own PC (Windows 10 and 11), and the photo is not sent anywhere.
- **Cable or Wi-Fi:** an estimate from response times (your own PC has to be on cable).
- Nearby Wi-Fi networks and Bluetooth devices, the USB devices of your PC and the speed they run at.
- **Device card:** everything the scanner knows about a device.
- **Network inventory as a PDF** with room for signatures. Once it is approved, the scanner points out devices that are not in it.
- **What has changed since last time:** which device appeared and which one disappeared.
- A second device handing out addresses on the network (installed Windows version).
- MAC addresses are shown in two notations and copied in three: AA-BB-CC-DD-EE-FF, AA:BB:CC:DD:EE:FF and AABBCCDDEEFF, so they fit the field of your router or switch right away.

For recognition it has 59,494 MAC vendor prefixes, about 1,270 rules for type, brand and model, 4,076 Bluetooth manufacturer IDs and the names of more than 20,000 USB devices built in.

There is also a [shared database](#shared-device-database) of models named by the users themselves. It is just starting out, and new answers are added every day. Taking part is voluntary: the database is off until you turn it on yourself. The scanner then asks only about devices whose model it does not know, and sends the first 6 characters of the MAC address, ports and services for that. Whether to share your own answers is a separate choice, and you see everything before it is sent. Device names, full MAC addresses and the addresses in your network are not sent.

Windows 7 SP1 (with .NET Framework 4.7.2), 10 and 11, Linux 64-bit. 14 languages. The Windows version runs without installation, has an optional installer and is digitally signed. Free, also for business use, no ads, no account. Open source (Apache 2.0).

## About

Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD, Cyprus. https://kdggold.com/

Project lead: Dmitry Kalinichenko

The Windows program is digitally signed by KDG GOLD & SILVER COIN PARTNERS LTD through Microsoft Artifact Signing. The certificate was issued by Microsoft after verifying the company.

The program is licensed under the Apache License 2.0, see LICENSE and NOTICE. The KDG Gold shared device database has its own terms, see DATABASE-TERMS.md.

## What it recognises

- Devices on cable and Wi-Fi, Bluetooth devices (4,076 manufacturer IDs) and everything connected to USB on this computer (it knows 20,437 USB devices by name; the Windows version also recognises 2,191 wireless receivers).
- For network devices: 59,494 MAC vendor prefixes and about 1,270 rules that identify the type, brand and model (831 patterns from Home Assistant and Rapid7 Recog, plus 441 Apple model codes).
- A device is identified by up to 10 criteria: MAC prefix, network name, mDNS services, open ports, web page title, login prompt, web server, SSH banner, DHCP request (Windows version) and the model a device reports about itself (HomeKit, Bonjour/mDNS, UPnP; from 1.38 also Cisco Small Business switches, asked directly, NAS that report their model over UPnP, and DABMAN internet radios, whose model is taken from the device name: only "DABMAN" and the model code, the rest of the name is not used as the model; from 1.39 also printers and MFPs that report their model over IPP, eSCL or WSD). A model the device reports is shown as a fact; guesses from ports and MAC are shown separately. Serial numbers and MAC addresses from such answers are not taken.
- In the device table, what the scanner knows for certain is shown as a fact, and a guess has a question mark, for example "Printer?". In the Windows version, click the question mark to confirm it or give another answer. From 1.42.1 the model stands in the same column ("What it is"), and the network map and the inventory show the same.
- Wi-Fi tab (from 1.35): a table of all networks in range with the Wi-Fi version (802.11b to Wi-Fi 7), band, channel, channel width, signal, security, channel load and number of connected devices, where the access point reports them. What it does not report stays empty.
- Device card (from 1.36): click the blue link in a row, and the bottom of the window shows everything the scanner knows about that device, Wi-Fi network, Bluetooth or USB device.
- USB tab (from 1.36): the USB version of each device and the speed it runs at now. If it can do better, the scanner says so, for example "5 Gbit/s, but capable of 10 Gbit/s".
- Bluetooth version of a device, where it can be read, and of this computer's own adapter.
- Brand and model from a photo of the label (from 1.42, needs Windows 10 or 11): Windows itself reads the text on your computer, without the internet. The scanner fills in the model only where it can tell which text on the label is the model, otherwise the field stays empty. You check and correct it before saving. The photo is not sent anywhere and no copy is kept.
- When people name different models for devices of the same kind, the menu shows how the answers are divided (from 1.42), for example "about 60% of the answers".
- iPhone and iPad (Windows version): right click, "Find the model via Bluetooth...". The scanner asks nearby iPhones and iPads for their model, only when you choose this, and you confirm which one it is.
- Lights in the top row, at the left above the IP addresses (from 1.37, Windows only): each one is a device found. It lights up when the device is found, blinks while the scanner really queries it, and then stays on. A green bar at the end means more than eight devices. When you measure the speed, each light takes the colour of its device: red - below 100 Mbit/s, yellow - from 100 Mbit/s, green - from 1 Gbit/s, light blue - from 2.5, blue - from 5, violet - from 10 Gbit/s, white - unknown. Ping cannot tell the steps above 1 Gbit/s apart, so those come from the network card and the switch port. With more than eight devices there are two bars: the left one shows the shares of slow devices, the right one the shares of fast ones (1 Gbit/s or more), grey if there are none. Point at the lights to see how many devices work at each speed. The same light stands before every IP address in the table and in the Speed column. The speed is now measured after every full scan; you can turn this off in the Scan menu.

## When the internet is down

- **"Why am I offline?"** (rebuilt in 1.42) checks the connection step by step and draws the path: this computer, the managed switch if it is known, the router, the connection to the provider, the internet. It shows which device the break is at, the reason if it can be established (for example a wrong gateway or DNS setting) and what to do. It names the place only when the checks prove it. If they do not, it says so.
- **"Connection quality"** (1.42) measures loss, delay and jitter to a device you choose and to the router at the same time, and sums it up in plain words.

## Network inventory (1.42)

For every device you can note what it is for, who is responsible, where it is and whether it is allowed. The scanner makes a numbered PDF with room for signatures. Once you mark the inventory as approved, the scanner points out devices that are not listed in it and devices that are not allowed.

MAC addresses can be shown with dashes or with colons. One click on the button in the MAC column header switches between them, so an address can be copied in the form the other program or router expects.

## Shared device database

The scanner is free and has no ads. It recognises devices by its built-in lists. The shared database adds the models named by KDG and by the people who use the scanner: you name a device, and scanners of other people recognise it; they name theirs, and yours recognises it.

- From 1.42 the database is not handed out as a file. If you connect it, the scanner asks the KDG server only about the devices of your network whose model is not known: from 1.42.1 it does not ask about a device whose model you or the device itself has named. Participants use the updated database every day.
- It is off until you turn it on: "Connect to the KDG shared database" in the Help menu. The window shows everything that is sent. You can change your choice at any time in the same menu. If you took part before 1.42, your "Yes" and "No" are still sent as before, but no questions are asked until you connect the database; "Stop sending my answers" in the same menu ends that too.
- A model confirmed by people from different networks is shown as a fact, the others as a question ("Is this ...?"). The right-click menu asks "Yes, it's..." or "No, it is something else".
- After a scan a line above the list offers to share, but only what is missing: a model that is not in the lists or not confirmed yet, or your correction. You tick the models and see everything that will be sent. Close it, and the same models are not offered again.
- If an answer does not get through, the scanner says so. It never resends anything by itself: choose "Send unsent answers" in the Help menu while the program is open.
- Limits: up to 50 new questions at once from one internet address, then about 10 more each day. Repeating a question does not count. The scanner asks about the remaining devices over the next days.
- Every answer is signed by KDG. The scanner does not accept a damaged or foreign answer.

What is sent with a question: the first 6 characters of the MAC address, ports (open ones, those announced by the device itself, and the standard ports of the services it announces) and services from a public list. A repeated question also carries the receipt the server gave for it, so that it is not counted again. If the server asks to confirm that you take part, the scanner sends the pass it received for your answer.

What is sent with an answer: the type, brand and model, the first 6 characters of the MAC address, the program version and your "Yes" or "No". A new model is also sent with its ports, services and the way the device named the model, but only after you have seen every row and pressed Send.

Not sent: the full MAC address, addresses in your network, device names, your own names and comments, the list of your network.

What the server keeps: it does not store the questions. To limit their number it keeps a keyed hash of your internet address and counters, no longer than 30 days after the last question. An answer is stored by KDG for one year with its date, the program version and a mark that this network has already answered about the model. A model that has been added to the database may stay there longer. Like any website, the server sees your internet address, and the hosting keeps a technical log of requests.

KDG uses the answers only for KDG Gold Scanner: new answers do not get into public files, and we do not pass them on to other programs or databases. The database has its own terms, see DATABASE-TERMS.md.

Versions 1.34 to 1.39.1 keep working with a small database file that no longer grows. To switch the server off completely, untick "Contact the shared database server" in the Help menu.

## New version notice

From 1.38 the scanner tells you when a new version is out. The news comes in a small signed public file (start.xml) that it downloads from feedback.kdggold.eu once a day; nothing about you or your network is sent with that download, and the file contains no models. "Help - Check for updates" asks for another small signed file (app.xml) only when you press it. The scanner never downloads or installs a new version by itself: it shows a line with a link to the program page. If it came from winget or Chocolatey and the catalog already has the new version, it shows the catalog's update command instead.

## Name sharing between your own scanners (off by default)

Several computers with the scanner in one office can share the names you gave your devices. It is off until you switch it on, and each computer has to be paired by hand: both screens show the same code and both people press "Allow". Only your names, places, "what it is", brand and model and (if you choose) comments are shared, keyed by the full MAC address, and only inside your own subnet, encrypted (TLS 1.2 with mutual certificates). Nothing goes through the internet or our server. A received name is applied only after your own scan finds that device, and your own name always wins; if two people named a device differently, the scanner asks.

## Download

Files are on the [Releases](https://github.com/MBCY65/KDG-Gold-Scanner/releases) page. Download the program only from there.

- Windows 7 SP1, 10 and 11: `KDG_Gold_Scanner_<version>.zip`. Unpack and run, installation is optional. Windows 7 needs .NET Framework 4.7.2 or newer and the usual Windows updates (TLS 1.2); the program says so if something is missing.
- Linux, 64-bit x86-64: `KDG_Gold_Scanner_<version>_Linux.tar.xz`. Unpack and run, no administrator rights. Tested on Ubuntu 26.04 LTS.

How to check a download:

- Windows: the program is digitally signed. Right click `KDG_Gold_Scanner.exe`, Properties, Digital Signatures: the signer must be KDG GOLD & SILVER COIN PARTNERS LTD.
- The Linux program is not signed. Compare the SHA-256 of the archive with the one on the release page.

## Portable or installed (Windows)

**Portable.** Works without administrator rights, and a port in Windows Firewall can be opened only with them. So it finds all the devices, but does not see who is connecting to the network right now, and it knows who hands out addresses only from Windows, so it cannot notice a second router doing that: those messages arrive at closed ports. On the other hand, it changes nothing in Windows and keeps its settings in the folder next to it, so you can carry it on a USB stick. If you no longer need it, delete the folder. If the program is started from a folder where it may not write, or from a temporary folder, it keeps the settings in your profile instead: `%APPDATA%\KDG\NetScanner`.

**Installed.** The installer runs with administrator rights: Windows asks for confirmation once. With these rights it allows the scanner to open two ports, UDP 67 and 68, while it is running. On exit the scanner closes them itself. So the installed version shows what the portable one cannot see: who is connecting to the network right now, and whether there is a second router in it that also hands out addresses. Because of such a router some devices lose the internet. After installation the program itself works with ordinary rights. Plus shortcuts and one device list for all users of the computer. To install, choose Help, "Install on this computer..." in the program.

## Updating

Run the new version and choose "Install on this computer..." again. Copies from winget or Chocolatey are updated by the catalog. The new version is checked before it replaces the old one: if it does not start, the old one stays as it was. Your names, places and settings are kept. If the scanner is open, it is closed first; a window that does not close within 15 seconds is ended (the list and settings are always written with a backup copy, so nothing is lost). A copy installed from winget or Chocolatey that kept its data next to itself moves the data to your profile once, so a catalog update cannot erase it.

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
- By default the scanner listens on no port at all. It only opens temporary sockets to send its requests and receive the replies.
- Portable (Windows) and Linux: no firewall changes, no services or scheduled tasks.
- Name sharing (off by default, only if you switch it on): the installed Windows version and the Linux version listen on TCP and UDP port 48138, only on the network addresses you selected and only for computers of your own subnet. The installed Windows version opens these ports in Windows Firewall only while sharing is on, for the scanner file only and for the local subnet only, and closes them the same way as UDP 67 and 68. The portable Windows version does not listen: it only connects to the other scanners.
- Installed on Windows: the scanner opens two inbound ports in Windows Firewall, UDP 67 and 68, to hear which devices ask for an address and who hands addresses out (and, only while name sharing is on, TCP and UDP 48138, see above). They are open for this program only and in private and domain networks only. On exit the scanner closes them. This is done by the scanner's own Windows scheduled task, running as SYSTEM, so the ports are closed even if the scanner crashes or is killed, and once more at boot.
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
- Windows 7: Bluetooth LE devices are not found (classic Bluetooth only), and some network card and USB speed details are not shown: Windows 7 does not provide them.
- Some network operations finish shortly after you press Stop, not immediately.
