package com.xiaoshuang.phonemic;

import android.app.*;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ServiceInfo;
import android.media.*;
import android.media.audiofx.AutomaticGainControl;
import android.media.audiofx.NoiseSuppressor;
import android.net.wifi.WifiManager;
import android.os.*;
import java.io.IOException;
import java.util.Arrays;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicBoolean;

public final class MicService extends Service {
    static volatile String status="未连接";
    static volatile boolean active,recording;
    static volatile String destination="";
    private static final String STOP="com.xiaoshuang.phonemic.STOP";
    private static final String CHANNEL="xiaoshuang_mic_v2";
    private static final int ID=1842, RATE=16000;
    private static final long WAKE_SLICE_MS = TimeUnit.MINUTES.toMillis(10);
    private static final long RECONNECT_WINDOW_MS = TimeUnit.MINUTES.toMillis(2);
    private final ExecutorService worker=Executors.newSingleThreadExecutor();
    private final Handler main=new Handler(Looper.getMainLooper());
    private volatile boolean stopping;
    private boolean running;
    private volatile SerialApi serial;
    private PowerManager.WakeLock wakeLock;
    private WifiManager.WifiLock wifiLock;

    @Override public IBinder onBind(Intent intent){return null;}
    @Override public int onStartCommand(Intent intent,int flags,int startId){
        if(intent==null||STOP.equals(intent.getAction())){stopSelf();return START_NOT_STICKY;}
        if(running)return START_NOT_STICKY;
        final Pairing pairing;
        try{pairing=Pairing.parse(intent.getStringExtra("pair"));}
        catch(IllegalArgumentException e){stopSelf();return START_NOT_STICKY;}
        var notifications=getSystemService(NotificationManager.class);
        var ch=new NotificationChannel(CHANNEL,"小双手机麦克风（保活）",NotificationManager.IMPORTANCE_DEFAULT);
        ch.setSound(null,null);
        ch.enableVibration(false);
        ch.enableLights(false);
        ch.setShowBadge(false);
        notifications.createNotificationChannel(ch);
        if(notifications.getNotificationChannel(CHANNEL).getImportance()==NotificationManager.IMPORTANCE_NONE){
            status="请先启用小双手机麦克风通知";stopSelf();return START_NOT_STICKY;
        }
        try{
            var note=notification("正在配对");
            if(Build.VERSION.SDK_INT>=29)
                startForeground(ID,note,ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE);
            else
                startForeground(ID,note);
            var power=getSystemService(PowerManager.class);
            wakeLock=power.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK,"XiaoShuang:MicSession");
            wakeLock.setReferenceCounted(false);
            wakeLock.acquire(WAKE_SLICE_MS);
            try{
                var wifi=(WifiManager)getApplicationContext().getSystemService(Context.WIFI_SERVICE);
                if(wifi!=null){
                    int mode=Build.VERSION.SDK_INT>=29?WifiManager.WIFI_MODE_FULL_LOW_LATENCY:WifiManager.WIFI_MODE_FULL_HIGH_PERF;
                    wifiLock=wifi.createWifiLock(mode,"XiaoShuang:MicWifi");
                    wifiLock.setReferenceCounted(false);
                    wifiLock.acquire();
                }
            }catch(RuntimeException ignored){}
            running=true;destination=pairing.title();status="正在连接电脑";active=true;
            worker.execute(()->runSession(pairing,intent.getStringExtra("device")));
        }catch(RuntimeException e){status="请解锁手机，在应用中授权后再启用";stopSelf();}
        return START_NOT_STICKY;
    }

    private Notification notification(String text){
        var open=PendingIntent.getActivity(this,0,new Intent(this,MainActivity.class),PendingIntent.FLAG_IMMUTABLE);
        var stop=PendingIntent.getService(this,1,new Intent(this,MicService.class).setAction(STOP),PendingIntent.FLAG_IMMUTABLE);
        var builder=new Notification.Builder(this,CHANNEL).setSmallIcon(android.R.drawable.ic_btn_speak_now)
            .setContentTitle("小双手机麦克风").setContentText(text).setOnlyAlertOnce(true)
            .setOngoing(true).setVisibility(Notification.VISIBILITY_PUBLIC).setContentIntent(open)
            .addAction(new Notification.Action.Builder(null,"断开",stop).build());
        if(Build.VERSION.SDK_INT>=31)
            builder.setForegroundServiceBehavior(Notification.FOREGROUND_SERVICE_IMMEDIATE);
        return builder.build();
    }

    private void report(String text){
        status=text;recording=text.startsWith("正在录音");
        main.post(()->{if(!stopping)getSystemService(NotificationManager.class).notify(ID,notification(text));});
    }

    private void renewWakeLock(){
        if(wakeLock!=null&&!stopping)wakeLock.acquire(WAKE_SLICE_MS);
    }

    private static final class AudioHandle {
        final AudioRecord record;
        final NoiseSuppressor ns;
        final AutomaticGainControl agc;
        AudioHandle(AudioRecord r,NoiseSuppressor ns,AutomaticGainControl agc){this.record=r;this.ns=ns;this.agc=agc;}
        void close(){
            if(ns!=null)try{ns.release();}catch(RuntimeException ignored){}
            if(agc!=null)try{agc.release();}catch(RuntimeException ignored){}
            if(record!=null){try{record.stop();}catch(RuntimeException ignored){}record.release();}
        }
    }

    private void runSession(Pairing pairing,String device){
        AudioHandle audio=null;MicApi api=null;
        boolean failed=false;
        long lastWakeRenew=SystemClock.elapsedRealtime();
        try{
            if(pairing.serial()){
                var adapter=getSystemService(android.bluetooth.BluetoothManager.class).getAdapter();
                serial=new SerialApi(adapter.getRemoteDevice(device),pairing.code());
                api=serial;
            }else api=new PinnedApi(pairing);
            if(stopping)return;
            api.claim();
            report("已待命（锁屏可用）· 按电脑快捷键开始听写");
            long reconnectSince=0;
            int retryBackoffMs=500;
            while(!stopping){
                long now=SystemClock.elapsedRealtime();
                if(now-lastWakeRenew>TimeUnit.MINUTES.toMillis(3)){
                    renewWakeLock();
                    lastWakeRenew=now;
                }
                String take;
                try{
                    take=api.state();
                    if(reconnectSince!=0){
                        reconnectSince=0;retryBackoffMs=500;
                        report("已重新连接 · 待命（锁屏可用）");
                    }
                }catch(PinnedApi.SessionEndedException ended){
                    throw ended;
                }catch(javax.net.ssl.SSLException ssl){
                    throw ssl;
                }catch(IOException netErr){
                    if(pairing.serial()||stopping)throw netErr;
                    if(reconnectSince==0){
                        reconnectSince=now;
                        report("网络波动，正在自动重连…");
                    }else if(now-reconnectSince>RECONNECT_WINDOW_MS){
                        throw netErr;
                    }
                    Thread.sleep(retryBackoffMs);
                    retryBackoffMs=Math.min(3000,retryBackoffMs*2);
                    continue;
                }
                if(stopping)break;
                if("idle".equals(take)){
                    Thread.sleep(pairing.serial()?50:10);
                    continue;
                }
                // Enter decoupled capture + async upload loop for this take.
                audio=beginAudio();
                report("正在录音，点断开可停止");
                streamTake(api,audio.record,take,pairing.serial());
                audio.close();audio=null;
                if(!stopping)report("已待命（锁屏可用）· 等待下次听写");
            }
        }catch(InterruptedException e){Thread.currentThread().interrupt();}
        catch(PinnedApi.SessionEndedException e){
            if(!stopping)status=e.getMessage()!=null?e.getMessage():"电脑已断开连接";
        }
        catch(Exception e){
            failed=true;
            if(!stopping)status=pairing.serial() ? "蓝牙串口连接失败，请检查 SPP 配对、端口和 115200 波特率。" :
                "127.0.0.1".equals(pairing.base().getHost()) ? "USB 直连失败，请确认调试授权并重新扫码。" :
                e instanceof javax.net.ssl.SSLException?
                "证书与扫码不符，请在电脑重新生成配对码。":
                "连接中断超过 2 分钟。确认同一网络后重新扫码。";
        }
        finally{
            if(audio!=null)audio.close();
            if(api!=null)try{api.close();}catch(IOException ignored){}
            if(!failed&&!stopping&&!status.contains("断开")&&!status.contains("过期"))status="已断开，请重新扫码";
            main.post(this::stopSelf);
        }
    }

    private void streamTake(MicApi api,AudioRecord record,String take,boolean isSerial)throws IOException,InterruptedException{
        if(isSerial){
            var samples=new short[1280];var bytes=new byte[2560];
            boolean firstBlock=true;
            try{
                while(!stopping){
                    int count=record.read(samples,0,firstBlock?640:samples.length,AudioRecord.READ_BLOCKING);
                    firstBlock=false;
                    if(count<=0)throw new IOException("无法读取手机麦克风");
                    if(stopping)break;
                    for(int i=0;i<count;i++){bytes[2*i]=(byte)samples[i];bytes[2*i+1]=(byte)(samples[i]>>8);}
                    if(!api.send(take,bytes,count*2))break;
                }
            }finally{Arrays.fill(samples,(short)0);Arrays.fill(bytes,(byte)0);}
            return;
        }
        // Decouple audio capture from HTTPS upload so transient Wi-Fi jitter never drops microphone frames.
        final var queue=new ArrayBlockingQueue<byte[]>(24);
        final var done=new AtomicBoolean(false);
        final var uploadErr=new java.util.concurrent.atomic.AtomicReference<IOException>();
        Thread uploader=new Thread(()->{
            try{
                while(!stopping&&(!done.get()||!queue.isEmpty())){
                    byte[] chunk=queue.poll(80,TimeUnit.MILLISECONDS);
                    if(chunk==null)continue;
                    try{
                        if(!api.send(take,chunk,chunk.length)){done.set(true);break;}
                    }finally{Arrays.fill(chunk,(byte)0);}
                }
            }catch(IOException e){uploadErr.set(e);done.set(true);}
            catch(InterruptedException e){Thread.currentThread().interrupt();done.set(true);}
        },"MicUpload");
        uploader.start();

        var samples=new short[960]; // 60ms steady chunks after a 40ms (640-sample) onset packet
        boolean firstBlock=true;
        long lastRenew=SystemClock.elapsedRealtime();
        try{
            while(!stopping&&!done.get()){
                long now=SystemClock.elapsedRealtime();
                if(now-lastRenew>TimeUnit.MINUTES.toMillis(3)){renewWakeLock();lastRenew=now;}
                int count=record.read(samples,0,firstBlock?640:samples.length,AudioRecord.READ_BLOCKING);
                firstBlock=false;
                if(count<=0)throw new IOException("无法读取手机麦克风");
                if(stopping||done.get())break;
                byte[] packet=new byte[count*2];
                for(int i=0;i<count;i++){packet[2*i]=(byte)samples[i];packet[2*i+1]=(byte)(samples[i]>>8);}
                if(!queue.offer(packet,500,TimeUnit.MILLISECONDS)){
                    Arrays.fill(packet,(byte)0);
                    done.set(true);
                    break;
                }
            }
        }finally{
            done.set(true);
            Arrays.fill(samples,(short)0);
            uploader.join(2500);
            byte[] leftover;
            while((leftover=queue.poll())!=null)Arrays.fill(leftover,(byte)0);
        }
        if(uploadErr.get()!=null)throw uploadErr.get();
    }

    private static AudioHandle beginAudio()throws IOException{
        int min=AudioRecord.getMinBufferSize(RATE,AudioFormat.CHANNEL_IN_MONO,AudioFormat.ENCODING_PCM_16BIT);
        if(min<=0)throw new IOException("设备不支持 16 kHz 录音");
        var r=new AudioRecord.Builder().setAudioSource(MediaRecorder.AudioSource.VOICE_RECOGNITION)
            .setAudioFormat(new AudioFormat.Builder().setSampleRate(RATE).setChannelMask(AudioFormat.CHANNEL_IN_MONO)
                .setEncoding(AudioFormat.ENCODING_PCM_16BIT).build())
            .setBufferSizeInBytes(Math.max(min,12800)).build();
        NoiseSuppressor ns=null;
        AutomaticGainControl agc=null;
        try{
            if(r.getState()!=AudioRecord.STATE_INITIALIZED)throw new IOException("录音设备无效");
            int sessionId=r.getAudioSessionId();
            try{
                if(NoiseSuppressor.isAvailable()){ns=NoiseSuppressor.create(sessionId);if(ns!=null)ns.setEnabled(true);}
            }catch(RuntimeException ignored){}
            try{
                if(AutomaticGainControl.isAvailable()){agc=AutomaticGainControl.create(sessionId);if(agc!=null)agc.setEnabled(true);}
            }catch(RuntimeException ignored){}
            r.startRecording();
            if(r.getRecordingState()!=AudioRecord.RECORDSTATE_RECORDING)throw new IOException("系统没有允许录音");
            return new AudioHandle(r,ns,agc);
        }catch(RuntimeException|IOException e){
            new AudioHandle(r,ns,agc).close();
            throw e;
        }
    }

    @Override public void onDestroy(){
        active=false;recording=false;
        stopping=true;worker.shutdownNow();
        if(serial!=null)serial.abort();
        if(wifiLock!=null&&wifiLock.isHeld())wifiLock.release();
        if(wakeLock!=null&&wakeLock.isHeld())wakeLock.release();
        stopForeground(STOP_FOREGROUND_REMOVE);
        if(!status.contains("失败")&&!status.contains("证书")&&!status.contains("权限")&&!status.contains("通知")&&!status.contains("中断"))status="已断开";
        super.onDestroy();
    }
}
