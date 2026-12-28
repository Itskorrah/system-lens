# 12. Read connections and devices as a normal user, and test only on request

Accepted, December 2026.

## Context

"Why is my connection slow or broken?" and "what state are my drivers in?" are questions about Windows, the router, the provider and the makers of the devices. Before building anything, it had to be clear what a normal user may read and do through documented means, and which computers a test would contact. The answers come from Microsoft's documentation. Where it is silent about rights, one real Windows 11 PC was read as a normal user, counting only.

**Reading without network traffic**

| What | How | Rights |
|---|---|---|
| Adapters, addresses, routers and name servers | [`GetAdaptersAddresses`](https://learn.microsoft.com/windows/win32/api/iphlpapi/nf-iphlpapi-getadaptersaddresses), [`GetIfEntry2`](https://learn.microsoft.com/windows/win32/api/netioapi/nf-netioapi-getifentry2) | Normal user |
| Which adapter leads to the internet | [`GetBestRoute2`](https://learn.microsoft.com/windows/win32/api/netioapi/nf-netioapi-getbestroute2), a look at the local table | Normal user |
| What Windows itself thinks of the connection | [`NetworkConnectivityLevel`](https://learn.microsoft.com/uwp/api/windows.networking.connectivity.networkconnectivitylevel). Microsoft calls it "only a hint" | Normal user |
| Wi-Fi signal, as bars | [`GetSignalBars`](https://learn.microsoft.com/uwp/api/windows.networking.connectivity.connectionprofile.getsignalbars) | Normal user |
| The proxy of this account | [`WinHttpGetIEProxyConfigForCurrentUser`](https://learn.microsoft.com/windows/win32/api/winhttp/nf-winhttp-winhttpgetieproxyconfigforcurrentuser) | Normal user |
| Devices, problem codes, driver version, date and maker | [`CM_Get_DevNode_Property`](https://learn.microsoft.com/windows/win32/api/cfgmgr32/nf-cfgmgr32-cm_get_devnode_propertyw) and the [problem codes](https://support.microsoft.com/windows/hardware/drivers/error-codes-in-device-manager-in-windows) | Normal user |

**Testing, which sends something**

| What | How | Rights |
|---|---|---|
| Does the router answer? | [ICMP echo](https://learn.microsoft.com/windows/win32/api/icmpapi/nf-icmpapi-icmpsendecho2), then [`GetIpNetEntry2`](https://learn.microsoft.com/windows/win32/api/netioapi/nf-netioapi-getipnetentry2), which also knows routers that ignore pings | Normal user |
| Does name lookup work? | [`DnsQuery`](https://learn.microsoft.com/windows/win32/api/windns/nf-windns-dnsquery_w) without the memory of this PC | Normal user |
| Is the internet there? | The [test page of Windows itself](https://learn.microsoft.com/windows-server/networking/ncsi/ncsi-overview) | Normal user |

**What needs administrator rights, and is therefore not offered**

- [Installing](https://learn.microsoft.com/windows/win32/api/newdev/nf-newdev-diinstalldriverw) or [rolling back](https://learn.microsoft.com/windows/win32/api/newdev/nf-newdev-dirollbackdriver) a driver.
- [Forgetting neighbours in the network](https://learn.microsoft.com/windows/win32/api/netioapi/nf-netioapi-flushipnettable2), resetting an adapter, and changing the name servers.
- Checking and repairing system files. [ADR 13](0013-no-elevated-helper-for-system-files.md) is about that.

**What is left out although it is possible**

| What | Reason |
|---|---|
| Name of the Wi-Fi, and networks nearby | Windows treats this as [your location](https://learn.microsoft.com/windows/win32/nativewifi/wi-fi-access-location-changes) and asks for consent. The bars are enough. |
| Download speed | Needs a large download from someone's server, and measures that server as well |
| The way behind the router, step by step | Contacts many strangers' computers and is easily misread |
| Looking for newer drivers | Windows Update and the makers do that |

## Decision

**The test contacts few places, and says which.** The page lists them before the button is pressed, with what each gets to see:

1. The router, inside your own network.
2. The name servers of your connections, asked for two names: `www.msftconnecttest.com` and `dns.msftncsi.com`. Over IPv6 the first is `ipv6.msftconnecttest.com`.
3. Windows' own test page at that address, over plain HTTP. Windows opens the same page by itself each time a PC connects, so nobody new learns anything. If a proxy is set by hand or by a script, the page is also opened through it. A proxy that Windows would have to look for in the network is not looked for, and the report names that as a limit.
4. Only if name lookup or the test page fails: one connection to `1.1.1.1`, a public name server of Cloudflare, which is closed again without sending anything. It is needed because "names cannot be found, but the internet works" cannot be told apart otherwise. An address without a name is the only way to ask.

**The list is part of the agreement.** The connection is read again when the button is pressed. If the places differ from those that were shown, nothing is sent and the new list is shown first.

**Nothing runs by itself**, nothing is repeated in the background, and neither addresses nor results are saved.

**Evidence decides, and silence is no evidence.** A router that ignores pings is normal. It counts as broken only if nothing behind it answers and Windows cannot find it in the local network either. Windows' own opinion is shown, but it never decides.

**Slow needs two signs.** Many routers answer pings late or not at all when they are busy with real work. A slow way to the router is therefore reported only if connections through it are noticeably late as well, and if most of that delay can come from this part.

**An old driver is not a problem.** The date comes from the maker. Drivers that belong to Windows are often dated 2006 [on purpose](https://devblogs.microsoft.com/oldnewthing/20170208-00/?p=95395). Only the problem code of a device counts. A device that was turned off is shown as turned off and not as a problem.

**It leads, and does not offer.** For drivers it leads to Windows Update and names the maker. It never links to a driver, because a link that ages is worse than none.

There is no new kind of step, so older versions can still read the history.

## Consequences

- If something on the way blocks Windows' test page, the page says that the internet is reached and only the test page is not.
- Unencrypted HTTP is used on purpose. A sign-in page of a hotel can only answer an unencrypted request, and the reply is compared with a known text and never shown.
- A connection to one page says little about a certain website, a game server or the speed of a download. The page says so.
- The limits for "slow" are constants in `ConnectionReport`. They rest on made-up series and may move with what testers report.
- Names of adapters and devices, the address of the router and that of the name server are now read. They are shown on this PC and kept only in memory.
