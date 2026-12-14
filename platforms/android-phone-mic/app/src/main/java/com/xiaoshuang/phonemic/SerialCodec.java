package com.xiaoshuang.phonemic;

import java.io.*;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.security.*;
import javax.crypto.*;
import javax.crypto.spec.*;

final class SerialCodec {
    private final SecretKeySpec key;
    private final byte[] id=new byte[8];

    SerialCodec(String code)throws GeneralSecurityException {
        key=new SecretKeySpec(MessageDigest.getInstance("SHA-256").digest(code.getBytes(StandardCharsets.US_ASCII)),"AES");
        new SecureRandom().nextBytes(id);
    }

    private byte[] nonce(int count){return ByteBuffer.allocate(12).put(id).putInt(count).array();}

    private byte[] crypt(int mode,byte[] iv,byte[] data)throws IOException {
        try{
            var cipher=Cipher.getInstance("AES/GCM/NoPadding");
            cipher.init(mode,key,new GCMParameterSpec(128,iv));
            return cipher.doFinal(data);
        }catch(GeneralSecurityException e){throw new IOException(e);}
    }

    byte[] encode(byte[] data,int count)throws IOException {
        byte[] iv=nonce(count);
        byte[] body=crypt(Cipher.ENCRYPT_MODE,iv,data);
        return ByteBuffer.allocate(body.length+16).putShort((short)0x5853).putShort((short)(body.length+12))
            .put(iv).put(body).array();
    }

    String read(DataInputStream input,int count)throws IOException {
        if(input.readUnsignedShort()!=0x5853)throw new IOException("无效串口帧");
        int size=input.readUnsignedShort();
        if(size!=32 && size!=76)throw new IOException("无效帧长度");
        byte[] iv=new byte[12];input.readFully(iv);
        if(!MessageDigest.isEqual(iv,nonce(count|Integer.MIN_VALUE)))throw new IOException("响应序号错误");
        byte[] body=new byte[size-12];input.readFully(body);
        String value=new String(crypt(Cipher.DECRYPT_MODE,iv,body),StandardCharsets.US_ASCII);
        if(!value.equals("idle")&&!value.matches("[0-9A-F]{48}"))throw new IOException("无效状态");
        return value;
    }

    static byte[] audio(String take,byte[] pcm,int length){
        var data=ByteBuffer.allocate(49+length/4).put((byte)3).put(take.getBytes(StandardCharsets.US_ASCII));
        for(int i=0;i+3<length;i+=4){
            int a=(short)((pcm[i]&255)|(pcm[i+1]<<8));
            int b=(short)((pcm[i+2]&255)|(pcm[i+3]<<8));
            int sample=(a+b)/2;
            int magnitude=Math.min(32635,Math.abs(sample))+132;
            int exp=24-Integer.numberOfLeadingZeros(magnitude);
            int mantissa=(magnitude>>(exp+3))&15;
            data.put((byte)~((sample<0?128:0)|(exp<<4)|mantissa));
        }
        return data.array();
    }
}
