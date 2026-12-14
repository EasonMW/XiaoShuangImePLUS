package com.xiaoshuang.phonemic;

import java.io.*;
import java.net.Proxy;
import java.security.*;
import java.security.cert.*;
import java.nio.charset.StandardCharsets;
import javax.net.ssl.*;

interface MicApi extends Closeable {
    public void claim() throws IOException;
    public String state() throws IOException;
    public boolean send(String take,byte[] bytes,int length) throws IOException;
}

final class PinnedApi implements MicApi {
    static final class SessionEndedException extends IOException {
        SessionEndedException(String message) { super(message); }
    }

    private final Pairing pairing;
    private final SSLSocketFactory sockets;
    private String token;
    private boolean waiting;
    PinnedApi(Pairing pairing) throws GeneralSecurityException {
        this.pairing=pairing;byte[] expected=pairing.pin();
        var trust=new X509TrustManager(){
            public X509Certificate[] getAcceptedIssuers(){return new X509Certificate[0];}
            public void checkClientTrusted(X509Certificate[] chain,String auth)throws CertificateException{throw new CertificateException("Not a client trust store");}
            public void checkServerTrusted(X509Certificate[] chain,String auth)throws CertificateException{
                if(chain==null||chain.length==0)throw new CertificateException("Missing server certificate");
                chain[0].checkValidity();
                try{
                    byte[] actual=MessageDigest.getInstance("SHA-256").digest(chain[0].getEncoded());
                    if(!MessageDigest.isEqual(expected,actual))throw new CertificateException("Certificate does not match QR");
                }catch(NoSuchAlgorithmException e){throw new CertificateException(e);}
            }
        };
        SSLContext context=SSLContext.getInstance("TLS");
        context.init(null,new TrustManager[]{trust},null);
        sockets=context.getSocketFactory();
    }
    public void claim()throws IOException{
        var c=open("/phone/claim","POST",4000);
        c.setRequestProperty("X-Pair-Key",pairing.code());
        int code=c.getResponseCode();
        if(code!=200){drainError(c);throw new SessionEndedException("配对码已过期或已使用");}
        token=readShort(c);
        if(!token.matches("[0-9A-F]{48}"))throw new SessionEndedException("无效会话");
    }
    public String state()throws IOException{
        var c=open(waiting?"/phone/state?wait=1":"/phone/state","GET",waiting?7000:4000);
        int code=c.getResponseCode();
        if(code==401||code==403||code==404){drainError(c);throw new SessionEndedException("电脑已结束配对");}
        if(code!=200){drainError(c);throw new IOException("服务状态异常 ("+code+")");}
        String state=readShort(c);
        if(!"idle".equals(state)&&!state.matches("[0-9A-F]{48}"))throw new IOException("录音状态无效");
        waiting="idle".equals(state);
        return state;
    }
    public boolean send(String take,byte[] bytes,int length)throws IOException{
        var c=open("/phone/audio","POST",4000);
        c.setRequestProperty("X-Take-Id",take);
        c.setRequestProperty("Content-Type","application/octet-stream");
        c.setDoOutput(true);c.setFixedLengthStreamingMode(length);
        try(var output=c.getOutputStream()){output.write(bytes,0,length);}
        int status=c.getResponseCode();
        if(status==204){drainInput(c);return true;}
        if(status==409){drainError(c);return false;}
        drainError(c);
        if(status==401||status==403)throw new SessionEndedException("电脑已结束配对");
        throw new IOException("音频上传失败 ("+status+")");
    }
    public void close()throws IOException{
        if(token==null)return;
        var c=open("/phone/stop","POST",2000);
        try{c.getResponseCode();drainInput(c);}finally{c.disconnect();}
    }
    private HttpsURLConnection open(String path,String method,int readTimeoutMs)throws IOException{
        var c=(HttpsURLConnection)pairing.base().resolve(path).toURL().openConnection(Proxy.NO_PROXY);
        c.setSSLSocketFactory(sockets); // Keep the platform hostname verifier, including IP SAN checks.
        c.setRequestMethod(method);c.setConnectTimeout(4000);c.setReadTimeout(readTimeoutMs);
        c.setInstanceFollowRedirects(false);c.setUseCaches(false);
        c.setRequestProperty("Connection","keep-alive");
        if(token!=null)c.setRequestProperty("X-Mic-Key",token);
        return c;
    }
    private static void drainInput(HttpsURLConnection c){
        try(var in=c.getInputStream()){if(in!=null)while(in.read()!=-1){}}catch(IOException ignored){}
    }
    private static void drainError(HttpsURLConnection c){
        try(var err=c.getErrorStream()){if(err!=null)while(err.read()!=-1){}}catch(IOException ignored){}
    }
    private static String readShort(HttpsURLConnection c)throws IOException{
        try(var in=c.getInputStream();var bytes=new ByteArrayOutputStream()){
            byte[] buf=new byte[64];int n;
            while((n=in.read(buf))>=0){
                if(bytes.size()+n>64)throw new IOException("响应过长");
                bytes.write(buf,0,n);
            }
            return new String(bytes.toByteArray(),StandardCharsets.US_ASCII);
        }
    }
}
