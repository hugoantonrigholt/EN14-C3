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
#    3 = router, 6 = dns, both sent empty: the laptop keeps its internet on wi-fi, the cable is only for miko
mkdir -p /etc/NetworkManager/dnsmasq-shared.d
printf 'dhcp-option=3\ndhcp-option=6\n' > /etc/NetworkManager/dnsmasq-shared.d/miko-cable.conf
if ! command -v dnsmasq > /dev/null; then
    echo "cable not set up: dnsmasq is missing (sudo apt install dnsmasq-base). the hotspot still works"
    exit 0
fi
if ! nmcli -t -f NAME connection show | grep -qx miko-cable; then
    # shared = the pi hands out addresses on eth0. priority 100 = wins over the default wired profile
    nmcli connection add type ethernet ifname eth0 con-name miko-cable ipv4.method shared \
        connection.autoconnect yes connection.autoconnect-priority 100 > /dev/null
fi
# only switch it on when it isn't on yet: switching it again would drop a laptop that is on the cable right now
if ! nmcli -t -f NAME connection show --active | grep -qx miko-cable; then
    nmcli connection up miko-cable > /dev/null 2>&1 || true  # fails when no cable is plugged in, that's fine
fi
echo "cable ready"
