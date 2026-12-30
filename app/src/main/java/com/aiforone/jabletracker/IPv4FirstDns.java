package com.aiforone.jabletracker;

import androidx.annotation.NonNull;

import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.UnknownHostException;
import java.util.ArrayList;
import java.util.List;

import okhttp3.Dns;

/**
 * Prefers IPv4 addresses ahead of IPv6 when resolving dual-stack hosts.
 * Prevents Clash/Mihomo/Sing-box TUN Fake-IP (198.18.x.x) from leaking through
 * poisoned or blocked IPv6 AAAA records, while keeping automatic IPv6 fallback
 * on IPv6-only networks.
 */
public final class IPv4FirstDns implements Dns {

    public static final IPv4FirstDns INSTANCE = new IPv4FirstDns();

    private IPv4FirstDns() {
    }

    @NonNull
    @Override
    public List<InetAddress> lookup(@NonNull String hostname) throws UnknownHostException {
        List<InetAddress> all = Dns.SYSTEM.lookup(hostname);
        if (all.size() <= 1) return all;
        List<InetAddress> v4 = new ArrayList<>(all.size());
        List<InetAddress> v6 = new ArrayList<>(all.size());
        for (InetAddress addr : all) {
            if (addr instanceof Inet4Address) {
                v4.add(addr);
            } else {
                v6.add(addr);
            }
        }
        if (v4.isEmpty() || v6.isEmpty()) return all;
        List<InetAddress> ordered = new ArrayList<>(all.size());
        ordered.addAll(v4);
        ordered.addAll(v6);
        return ordered;
    }
}
