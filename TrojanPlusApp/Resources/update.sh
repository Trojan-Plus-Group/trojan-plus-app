#!/bin/sh
set -eu

chmod +x gfwlist2dnsmasq.sh
./gfwlist2dnsmasq.sh -l -o gfwlist.txt

# Mainland ranges: mayaxcn/china-ip-list chnroute.txt (IPv4) and chnroute_v6.txt (IPv6).
base=https://raw.githubusercontent.com/mayaxcn/china-ip-list/refs/heads/master
tmp=$(mktemp -d .cn_mainland_ips.XXXXXX)
trap 'rm -rf "$tmp"' EXIT
trap 'exit 1' HUP INT TERM
curl -fsSL "$base/chnroute.txt" -o "$tmp/ipv4"
curl -fsSL "$base/chnroute_v6.txt" -o "$tmp/ipv6"
python3 - "$tmp" <<'PY'
from ipaddress import ip_network
from pathlib import Path
import sys

root = Path(sys.argv[1])
with (root / 'combined').open('wb') as output:
    for family in (4, 6):
        lines = (root / f'ipv{family}').read_bytes().replace(b'\r', b'').decode('ascii').split('\n')
        if lines[-1] == '':
            lines.pop()
        if not lines or any(not line.partition('/')[2].isdecimal() or '%' in line
                            or ip_network(line).version != family for line in lines):
            sys.exit(f'Invalid IPv{family} CIDR list')
        output.write(('\n'.join(lines) + '\n').encode('ascii'))
PY
mv -f "$tmp/combined" cn_mainland_ips.txt
