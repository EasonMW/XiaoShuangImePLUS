package com.xiaoshuang.phonemic;

import android.app.Activity;
import android.content.Intent;
import android.hardware.Camera;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.view.SurfaceHolder;
import android.view.SurfaceView;
import android.widget.*;
import com.google.zxing.*;
import com.google.zxing.common.HybridBinarizer;
import com.google.zxing.qrcode.QRCodeReader;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

@SuppressWarnings("deprecation")
public final class ScanActivity extends Activity implements SurfaceHolder.Callback {
    private Camera camera;
    private TextView status;
    private SurfaceView view;
    private final Handler ui = new Handler(Looper.getMainLooper());
    private final ExecutorService decoder = Executors.newSingleThreadExecutor();
    private boolean resumed, ready, done;

    @Override public void onCreate(Bundle b) {
        super.onCreate(b);
        LinearLayout root = new LinearLayout(this);root.setOrientation(LinearLayout.VERTICAL);root.setFitsSystemWindows(true);
        status=new TextView(this);status.setText("对准电脑面板上「安卓 App」的二维码");root.addView(status);
        view=new SurfaceView(this);view.getHolder().addCallback(this);
        root.addView(view,new LinearLayout.LayoutParams(-1,0,1));setContentView(root);
    }
    @Override protected void onResume(){super.onResume();resumed=true;open();}
    @Override protected void onPause(){resumed=false;closeCamera();super.onPause();}
    @Override protected void onDestroy(){done=true;ui.removeCallbacksAndMessages(null);decoder.shutdownNow();super.onDestroy();}
    @Override public void surfaceCreated(SurfaceHolder holder){ready=true;open();}
    @Override public void surfaceChanged(SurfaceHolder holder,int format,int w,int h){}
    @Override public void surfaceDestroyed(SurfaceHolder holder){ready=false;closeCamera();}
    private void open() {
        if (!resumed||!ready||done||camera!=null) return;
        try{
            camera=Camera.open();Camera.Parameters p=camera.getParameters();
            var modes=p.getSupportedFocusModes();
            if(modes!=null&&modes.contains(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE))
                p.setFocusMode(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE);
            camera.setParameters(p);camera.setDisplayOrientation(90);
            camera.setPreviewDisplay(view.getHolder());camera.startPreview();schedule();
        }catch(Exception e){closeCamera();status.setText("无法打开相机。返回后可用粘贴配对码。");}
    }
    private void closeCamera(){
        if(camera!=null){try{camera.setPreviewCallback(null);camera.stopPreview();}catch(RuntimeException ignored){}
            camera.release();camera=null;}
    }
    private void schedule(){
        if(camera==null||!resumed||done)return;
        try{camera.setOneShotPreviewCallback((bytes,c)->{
            if(!resumed||done||c!=camera||bytes==null)return;
            var size=c.getParameters().getPreviewSize();
            int w=size.width,h=size.height;
            decoder.execute(()->{
                String hit=null;
                try {
                    var src=new PlanarYUVLuminanceSource(bytes,w,h,0,0,w,h,false);
                    hit=new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(src))).getText();
                    Pairing.parse(hit);
                }catch(Exception ignored){hit=null;}
                final String code=hit;
                ui.post(()->{
                    if(done||!resumed||c!=camera)return;
                    if(code!=null){
                        done=true;setResult(RESULT_OK,new Intent().putExtra("pair",code));finish();
                    }else ui.postDelayed(this::schedule,120);
                });
            });
        });}catch(RuntimeException e){closeCamera();}
    }
}
