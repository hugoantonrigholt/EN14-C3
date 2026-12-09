#!/bin/bash
# what the web app's "Set up Miko" button runs on the pi, as root, after copying the files to /tmp/miko.
# safe to run again: the button is also how new camera code gets onto the pi.
set -e

# 1. the camera code, where miko-camera.service expects it
mkdir -p /opt/miko-camera
cp /tmp/miko/stream.py /opt/miko-camera/stream.py
cp /tmp/miko/openflexure_imx219.json /opt/miko-camera/openflexure_imx219.json
cp /tmp/miko/miko-camera.service /etc/systemd/system/miko-camera.service

# 2. picamera2 is already on the normal raspberry pi os, but not on the lite version. then install it once
#    (this needs internet, so the hotspot)
if ! python3 -c "import picamera2" 2> /dev/null; then
    echo "installing picamera2 (lite image)"
    apt-get update > /dev/null && apt-get install -y --no-install-recommends python3-picamera2 > /dev/null
fi

# 3. start the camera server now, and at every boot from now on
systemctl daemon-reload
systemctl enable miko-camera
systemctl restart miko-camera
# restart always says ok, also when stream.py crashes straight away. so wait a bit and look again
sleep 4
if ! systemctl is-active --quiet miko-camera; then
    echo "the camera server crashed on start:"
    journalctl -u miko-camera -n 5 --no-pager
    exit 1
fi
echo "camera server started"

# 4. the ethernet cable. a laptop on the cable gets an address from the pi, so no laptop needs settings.
#    the pi has two addresses on the cable:
#    10.42.0.1    hands out 10.42.0.x to the laptop (dhcp)
#    169.254.42.1 for a laptop that didn't get one and gave itself a 169.254.x.x address (windows does that
#                 when the cable goes in before the pi has started, and then only asks again after 5 minutes)
#    everything that goes wrong here starts with WARNING: the Set up Miko button shows those lines in orange.
#    the camera works either way over the hotspot, so none of this stops the script
cable_warning() {
    echo "WARNING cable: $1"
    exit 0
}

if ! command -v nmcli > /dev/null; then
    cable_warning "this pi has no NetworkManager (older Raspberry Pi OS?), flash Raspberry Pi OS Bookworm or newer"
fi

# networkmanager needs dnsmasq to hand out addresses, and a firewall tool for its 'shared' mode.
# not every image has them. install them now, the pi is on the hotspot with internet during setup
missing=""
command -v dnsmasq > /dev/null || missing="$missing dnsmasq-base"
command -v nft > /dev/null || command -v iptables > /dev/null || missing="$missing nftables"
if [ -n "$missing" ]; then
    echo "installing$missing (for the cable)"
    apt-get install -y --no-install-recommends $missing > /dev/null 2>&1 \
        || { apt-get update > /dev/null 2>&1 && apt-get install -y --no-install-recommends $missing > /dev/null 2>&1; } \
        || cable_warning "couldn't install$missing: no internet? put the pi on the hotspot and press Set up Miko again"
fi

# 3 = router, 6 = dns, both sent empty: the laptop keeps its internet on wi-fi, the cable is only for miko
mkdir -p /etc/NetworkManager/dnsmasq-shared.d
printf 'dhcp-option=3\ndhcp-option=6\n' > /etc/NetworkManager/dnsmasq-shared.d/miko-cable.conf

# shared = the pi hands out addresses on eth0. priority 100 = wins over the default wired profile.
# modify every time, so a pi that was set up with an older version of this script gets the new settings too
settings="ipv4.method shared ipv4.addresses 10.42.0.1/24,169.254.42.1/16 ipv6.method link-local
          connection.autoconnect yes connection.autoconnect-priority 100"
if nmcli -t -f NAME connection show | grep -qx miko-cable; then
    nmcli connection modify miko-cable $settings || cable_warning "nmcli couldn't change miko-cable"
else
    nmcli connection add type ethernet ifname eth0 con-name miko-cable $settings > /dev/null \
        || cable_warning "nmcli couldn't make miko-cable"
fi

if [ "$(cat /sys/class/net/eth0/carrier 2> /dev/null)" != "1" ]; then
    # no cable in now. networkmanager switches miko-cable on by itself when one goes in
    echo "cable ready (no cable plugged in right now)"
    exit 0
fi

# a cable is in: switch miko-cable on and check it really works, instead of trusting nmcli
if nmcli -t -f NAME connection show --active | grep -qx miko-cable; then
    # already on: reapply = new settings without dropping a laptop that is on the cable right now
    nmcli device reapply eth0 > /dev/null 2>&1 || nmcli connection up miko-cable > /dev/null 2>&1 || true  # checked below
else
    error=$(nmcli --wait 20 connection up miko-cable 2>&1) || cable_warning "networkmanager couldn't switch it on: $error"
fi
sleep 2
ip -4 addr show eth0 | grep -q "10.42.0.1/" || cable_warning "eth0 didn't get 10.42.0.1: $(ip -4 -o addr show eth0 | awk '{print $4}' | tr '\n' ' ')"
pgrep -f "dnsmasq.*10.42.0.1" > /dev/null || cable_warning "dnsmasq isn't running on eth0, so the laptop gets no address: $(journalctl -u NetworkManager -n 3 --no-pager | grep -i dnsmasq | tail -1)"
echo "cable ready (10.42.0.1, and 169.254.42.1 as a backup)"
