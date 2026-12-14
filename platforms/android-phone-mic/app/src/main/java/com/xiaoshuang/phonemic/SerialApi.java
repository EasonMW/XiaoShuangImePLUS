package com.xiaoshuang.phonemic;

import android.bluetooth.BluetoothDevice;
import android.bluetooth.BluetoothSocket;
import java.io.*;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.security.*;
import java.util.UUID;
import java.util.concurrent.*;
import javax.crypto.*;
import javax.crypto.spec.*;

final class SerialApi implements MicApi {
    private final BluetoothSocket socket;
    private final SerialCodec codec;
    private final ScheduledExecutorService watchdog=Executors.newSingleThreadScheduledExecutor();
    private volatile String current;
    private volatile long lastReply;
    private volatile boolean closed;
    private int sent;

    SerialApi(BluetoothDevice device,String code)throws IOException,GeneralSecurityException {
        socket=device.createRfcommSocketToServiceRecord(UUID.fromString("00001101-0000-1000-8000-00805f9b34fb"));
        codec=new SerialCodec(code);
    }

    public void claim()throws IOException {
        var deadline=watchdog.schedule(this::abort,12,TimeUnit.SECONDS);
        socket.connect();
        deadline.cancel(false);
        lastReply=System.nanoTime();
        watchdog.scheduleAtFixedRate(()->{
            if(System.nanoTime()-lastReply>TimeUnit.SECONDS.toNanos(3))abort();
        },1,1,TimeUnit.SECONDS);
        write(new byte[]{1});
        var input=new DataInputStream(socket.getInputStream());
        current=codec.read(input,0);
        lastReply=System.nanoTime();
        // Read acknowledgments independently so the UART round trip does not stall AudioRecord.
        new Thread(()->{
            try{
                for(int i=1;!closed;i++){
                    current=codec.read(input,i);
                    lastReply=System.nanoTime();
                }
            }catch(IOException e){abort();}
        },"Mic-SPP").start();
    }

    private void write(byte[] data)throws IOException {
        if(closed)throw new IOException("串口已断开");
        socket.getOutputStream().write(codec.encode(data,sent++));
    }

    public String state()throws IOException {
        if(closed)throw new IOException("串口已断开");
        String value=current;
        if("idle".equals(value))write(new byte[]{2});
        return value;
    }

    public boolean send(String take,byte[] pcm,int length)throws IOException {
        if(!take.equals(current))return false;
        write(SerialCodec.audio(take,pcm,length));
        return true;
    }

    void abort(){
        closed=true;
        try{socket.close();}catch(IOException ignored){}
        watchdog.shutdownNow();
    }

    public void close()throws IOException {
        try{if(!closed && current!=null)write(new byte[]{4});}
        finally{abort();}
    }
}
