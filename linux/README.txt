KDG Gold Scanner 1.42 for Linux x86-64

Run ./KDG_Gold_Scanner from a writable folder. If the executable bit was lost
when copying the file, run chmod +x KDG_Gold_Scanner first. Use the scanner
only on networks you are authorised to manage.

Press F5 to scan and Esc to stop. Click the gauge in the Speed header to
measure speeds. Hover over the switch above the IP column for the colour key.
Click the switch to change the brightness. Right-click a column header to
choose columns or change the MAC address format.

Shared device database

The scanner recognises devices by its built-in lists. If you choose "Connect
to the KDG shared database" in Help, it also asks the KDG server about the
devices of your network whose model it did not find. It is off until you turn
it on, and the window shows everything that is sent: the first 6 characters
of the MAC address, ports and services. The database itself is not downloaded.

The database indicator on the menu bar: green means you are connected, yellow
means the database is available but not connected, and red means the server
file could not be read yet. Click it to see the options.

To answer, right-click a device or click the question mark beside the
suggested model. Your "Yes" and "No" are sent only with your consent. Before
submitting a new model, check the fields in the preview and remove serial
numbers or personal information. Closing the preview declines that submission.

After a scan a line above the list offers to share only what the database
lacks: a model it does not have or has not confirmed yet, or your correction.
You tick the models and see every field before anything is sent. An answer
that did not get through is never resent by itself: use "Send unsent answers"
in the Help menu while the program is open.

The server sees your public IP address, like any website. It does not store
the questions.

Settings are stored in settings.xml and the server's answers in answers.xml in
the app data directory. See About for the device list location. To switch the
server off completely, untick "Contact the shared database server" in Help. A shared directory
configured in scan settings exchanges model records, including MAC addresses,
with other computers that can access that directory. Use a trusted folder.

Optional desktop integration

The scan sound uses paplay or aplay. RDP requires a registered rdp:// handler.
Opening shared folders requires a file manager with SMB support. The tray icon
is available on desktops that support it. Automatic crash reports are optional
and can be turned off in Help.
