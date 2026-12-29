# Troubleshooting

Start with the status line in the management window and the log below it (`C:\Program Files\RdpWhitelist\service.log`).

## I cannot connect from an address that should be allowed

1. Check the address you really connect from, for example with a "what is my IP" page. Mobile networks and VPNs change it.
2. At the computer, open RDP Whitelist and check that the address or its country is on the list.
3. Look in the log for "Cannot update country" or "Cannot resolve".
4. Another product can still block the connection. Check the security suite, the router's port forwarding and whether Remote Desktop is enabled.
5. To find out whether RDP Whitelist is the cause, use **Disable protection** briefly and try again. RDP is open to everyone meanwhile.

## I am locked out

You need another way in: the keyboard, or a different remote access tool. Then add your address in the management window. If the window does not open, run this in an elevated PowerShell. It removes the protection completely:

```powershell
& "C:\Program Files\RdpWhitelist\RdpWhitelist.exe" --uninstall
```

## A blocked address could still connect

The tray icon should turn red and name the address. Then:

1. Check that the address is not covered by a country or network on the list.
2. Check that the connection was really RDP to this computer. TeamViewer and similar tools are not filtered, and connections through a gateway or tunnel carry the gateway's address.
3. See which connections reached RDP:

   ```powershell
   Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-RemoteDesktopServices-RdpCoreTS/Operational'; Id=131} -MaxEvents 20 | Select-Object TimeCreated, Message
   ```

4. See which filters exist, in an elevated PowerShell. Search the file for "RDP Whitelist":

   ```powershell
   netsh wfp show filters file="$env:TEMP\filters.xml"
   ```

## The shield is red

| Status | Meaning |
|---|---|
| Service: stopped | Start it with **Restart protection**. The filters are still active. |
| Service: not installed | Use **Enable protection**. RDP is not protected. |
| checking... | The service has just started. Wait a minute. |
| (outdated) | The service has stopped reporting. Use **Restart protection** and check the log. |
| WARNING: ... reached RDP | See the previous section. |
| Error: ... | The previous filters are still active. The log has the details. |

## No tray icon

Look behind the **^** arrow. If you chose **Hide icon**, open RDP Whitelist from the Start menu to bring it back. The icon has no effect on the protection.
