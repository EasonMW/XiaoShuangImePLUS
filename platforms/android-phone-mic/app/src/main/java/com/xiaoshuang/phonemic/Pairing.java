package com.xiaoshuang.phonemic;

import android.net.Uri;
import java.net.URI;
import java.util.Arrays;
import java.util.HashSet;

final class Pairing {
    private final URI base;
    private final byte[] pin;
    private final String code;
    private Pairing(URI base, byte[] pin, String code) { this.base=base;this.pin=pin;this.code=code; }
    boolean serial(){return "spp".equals(base.getScheme());}
    String title(){return serial() ? "蓝牙串口 " + base.getAuthority() :
        "127.0.0.1".equals(base.getHost()) ? "USB 直连" : base.getAuthority();}
    URI base(){return base;}
    byte[] pin(){return pin.clone();}
    String code(){return code;}
    static Pairing parse(String raw) {
        if(raw==null||raw.length()>1200)throw new IllegalArgumentException();
        Uri qr=Uri.parse(raw);
        if(!"xiaoshuangmic".equals(qr.getScheme())||!"pair".equals(qr.getAuthority())||qr.getFragment()!=null||
            (qr.getPath()!=null&&!qr.getPath().isEmpty()))throw new IllegalArgumentException();
        if(qr.getQueryParameterNames().equals(new HashSet<>(Arrays.asList("serial","code")))){
            String port=qr.getQueryParameter("serial"),key=qr.getQueryParameter("code");
            if(qr.getQueryParameters("serial").size()!=1||qr.getQueryParameters("code").size()!=1||
                port==null||!port.matches("COM[1-9][0-9]{0,4}")||key==null||!key.matches("[0-9A-F]{48}"))
                throw new IllegalArgumentException();
            return new Pairing(URI.create("spp://"+port),new byte[0],key);
        }
        if(!qr.getQueryParameterNames().equals(new HashSet<>(Arrays.asList("url","pin","code"))))
            throw new IllegalArgumentException();
        for(String k: new String[]{"url","pin","code"}) if(qr.getQueryParameters(k).size()!=1)throw new IllegalArgumentException();
        URI base;
        try {base=URI.create(qr.getQueryParameter("url"));}catch(RuntimeException e){throw new IllegalArgumentException();}
        if(!"https".equals(base.getScheme())||!allowedAddress(base.getHost())||base.getPort()<1||base.getPort()>65535||
            base.getUserInfo()!=null||base.getQuery()!=null||base.getFragment()!=null||
            (base.getPath()!=null&&!base.getPath().isEmpty()&&!base.getPath().equals("/")))throw new IllegalArgumentException();
        String fp=qr.getQueryParameter("pin"),code=qr.getQueryParameter("code");
        if(fp==null||!fp.matches("[0-9A-Fa-f]{64}")||code==null||!code.matches("[0-9A-F]{48}")) throw new IllegalArgumentException();
        byte[] pin=new byte[32];for(int i=0;i<pin.length;i++)pin[i]=(byte)Integer.parseInt(fp.substring(2*i,2*i+2),16);
        return new Pairing(base,pin,code);
    }
    private static boolean allowedAddress(String name){
        if(name==null||!name.matches("[0-9]{1,3}(\\.[0-9]{1,3}){3}"))return false;
        String[] bits=name.split("\\.");
        int[] octets=new int[4];
        for(int i=0;i<4;i++){octets[i]=Integer.parseInt(bits[i]);if(octets[i]>255||!bits[i].equals(Integer.toString(octets[i])))return false;}
        return "127.0.0.1".equals(name) || octets[0]==10 || octets[0]==172&&octets[1]>=16&&octets[1]<=31 ||
            octets[0]==192&&octets[1]==168 || octets[0]==169&&octets[1]==254;
    }
}
