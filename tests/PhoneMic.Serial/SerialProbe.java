package com.xiaoshuang.phonemic;

import java.io.*;
import java.net.*;

public class SerialProbe {
    public static void main(String[] args)throws Exception {
        var control=new BufferedReader(new InputStreamReader(System.in));
        var codec=new SerialCodec(control.readLine());
        try(var socket=new Socket("127.0.0.1",Integer.parseInt(args[0]))){
            socket.setSoTimeout(3000);
            var out=socket.getOutputStream();
            var in=new DataInputStream(socket.getInputStream());
            out.write(codec.encode(new byte[]{1},0));
            if(!codec.read(in,0).equals("idle")||!"go".equals(control.readLine()))throw new IOException();
            out.write(codec.encode(new byte[]{2},1));
            String take=codec.read(in,1);
            if(take.length()!=48)throw new IOException();
            byte[] pcm=new byte[3200];
            for(int i=0;i<pcm.length;i+=2){
                int v=i%8<4?10000:-10000;
                pcm[i]=(byte)v;pcm[i+1]=(byte)(v>>8);
            }
            for(int i=2;i<12;i++){
                out.write(codec.encode(SerialCodec.audio(take,pcm,pcm.length),i));
                if(!take.equals(codec.read(in,i)))throw new IOException();
            }
            System.out.println("received");
            if(!"tamper".equals(control.readLine()))throw new IOException();
            var corrupt=codec.encode(new byte[]{2},12);
            corrupt[corrupt.length-1]^=1;
            out.write(corrupt);
        }
    }
}
