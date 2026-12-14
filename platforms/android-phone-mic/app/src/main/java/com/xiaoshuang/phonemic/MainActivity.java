package com.xiaoshuang.phonemic;

import android.Manifest;
import android.app.Activity;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.PowerManager;
import android.provider.Settings;
import android.widget.*;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.view.Gravity;
import android.view.View;
import java.util.ArrayList;

public final class MainActivity extends Activity {
    private EditText pairing;
    private TextView status,headline,device,keepAliveText;
    private LinearLayout card,connect,keepAliveCard;
    private Button disconnect,enableButton,keepAliveButton;
    private String pending;
    private int ink,muted,surface,accent,background,soft;
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final Runnable refresh = new Runnable() {
        public void run() { render(); handler.postDelayed(this, 400); }
    };

    private int dp(int value){return Math.round(value*getResources().getDisplayMetrics().density);}
    private GradientDrawable shape(int color,int radius){
        var bg=new GradientDrawable();
        bg.setColor(color);bg.setCornerRadius(dp(radius));return bg;
    }
    private void add(LinearLayout parent,View child,int margin,int height){
        var lp=new LinearLayout.LayoutParams(-1,height<0?height:dp(height));
        lp.topMargin=dp(margin);parent.addView(child,lp);
    }
    private LinearLayout panel(LinearLayout parent,int color,int top){
        var group=new LinearLayout(this);
        group.setOrientation(LinearLayout.VERTICAL);group.setPadding(dp(20),dp(20),dp(20),dp(20));
        group.setBackground(shape(color,22));add(parent,group,top,-2);return group;
    }
    private TextView label(LinearLayout parent,String value,int size,int color,boolean bold,int top){
        var v=new TextView(this);v.setText(value);v.setTextColor(color);v.setTextSize(size);
        v.setLineSpacing(dp(3),1);
        if(bold)v.setTypeface(Typeface.DEFAULT_BOLD);
        add(parent,v,top,-2);return v;
    }
    private Button button(LinearLayout parent,String title,boolean primary,View.OnClickListener onClick){
        var b=new Button(this);b.setText(title);b.setAllCaps(false);b.setTextSize(16);
        b.setTextColor(primary?0xffffffff:ink);b.setTypeface(Typeface.DEFAULT_BOLD);
        b.setStateListAnimator(null);b.setBackground(new android.graphics.drawable.RippleDrawable(
            android.content.res.ColorStateList.valueOf(0x22628fff),shape(primary?accent:soft,14),null));
        b.setOnClickListener(onClick);add(parent,b,14,54);return b;
    }

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        boolean dark=(getResources().getConfiguration().uiMode&0x30)==0x20;
        ink=dark?0xffedf3ff:0xff0f172a;muted=dark?0xffb2c2db:0xff475569;
        surface=dark?0xff1e293b:0xffffffff;accent=0xff2563df;
        background=dark?0xff101827:0xfff5f7fb;soft=dark?0xff2a3a51:0xffeaf0fb;
        getWindow().setStatusBarColor(background);getWindow().setNavigationBarColor(background);
        getWindow().getDecorView().setSystemUiVisibility(dark?0:View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR|View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR);
        var content=new LinearLayout(this);content.setOrientation(LinearLayout.VERTICAL);
        content.setPadding(dp(20),dp(24),dp(20),dp(32));
        var scroll=new ScrollView(this);scroll.setFitsSystemWindows(true);scroll.setBackgroundColor(background);
        scroll.addView(content);setContentView(scroll);
        label(content,"小双输入法  PLUS",13,dark?0xff92b9ff:accent,true,0);
        label(content,"手机麦克风",30,ink,true,6);
        card=panel(content,accent,22);
        device=label(card,"",14,0xffe5edff,false,0);
        headline=label(card,"",26,0xffffffff,true,12);
        status=label(card,"",14,0xfff4f8ff,false,10);
        disconnect=button(content,"断开连接",false,v->stopService(new Intent(this,MicService.class)));
        connect=panel(content,surface,16);
        label(connect,"连接电脑",19,ink,true,0);
        label(connect,"在电脑打开「设置中心 → 语音输入」，选择安卓 App，生成配对码。",14,muted,false,8);
        button(connect,"扫描电脑二维码",true,v->{
            if(checkSelfPermission(Manifest.permission.CAMERA)==PackageManager.PERMISSION_GRANTED)scan();
            else requestPermissions(new String[]{Manifest.permission.CAMERA},10);
        });
        pairing=new EditText(this);pairing.setHint("粘贴配对码");pairing.setSingleLine(true);
        pairing.setTextColor(ink);pairing.setHintTextColor(muted);pairing.setTextSize(14);
        pairing.setPadding(dp(14),0,dp(14),0);pairing.setBackground(shape(soft,12));
        pairing.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        pairing.setInputType(android.text.InputType.TYPE_CLASS_TEXT|android.text.InputType.TYPE_TEXT_VARIATION_PASSWORD);
        pairing.setSaveEnabled(false);pairing.setVisibility(View.GONE);add(connect,pairing,14,52);
        var manual=button(connect,"手动输入配对码",false,v->{
            pairing.setVisibility(View.VISIBLE);pairing.requestFocus();v.setVisibility(View.GONE);
            getSystemService(android.view.inputmethod.InputMethodManager.class).showSoftInput(pairing,0);
        });
        enableButton=button(connect,"启用麦克风",true,v->enable());
        pairing.addTextChangedListener(new android.text.TextWatcher(){
            public void beforeTextChanged(CharSequence s,int start,int count,int after){}
            public void onTextChanged(CharSequence s,int start,int before,int count){}
            public void afterTextChanged(android.text.Editable text){
                try{pending=Pairing.parse(text.toString().trim()).title();}
                catch(IllegalArgumentException e){pending=null;}
                manual.setVisibility(pending==null&&pairing.getVisibility()!=View.VISIBLE?View.VISIBLE:View.GONE);
                render();
            }
        });
        keepAliveCard=panel(content,surface,16);
        label(keepAliveCard,"锁屏与后台保活",17,ink,true,0);
        keepAliveText=label(keepAliveCard,"",13,muted,false,6);
        keepAliveButton=button(keepAliveCard,"开启忽略电池优化（推荐）",false,v->requestKeepAlive());
        label(content,"录音只在电脑发起听写后开始。音频由电脑本地识别，手机通知栏可随时断开。",13,muted,false,16);
        receive(getIntent());render();
    }

    private boolean isBatteryExempt(){
        var pm=getSystemService(PowerManager.class);
        return pm!=null&&pm.isIgnoringBatteryOptimizations(getPackageName());
    }

    private void requestKeepAlive(){
        try{
            var intent=new Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS,
                Uri.parse("package:"+getPackageName()));
            startActivity(intent);
        }catch(RuntimeException e){
            try{
                startActivity(new Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS));
            }catch(RuntimeException ignored){
                Toast.makeText(this,"请在系统电池设置中允许本应用后台运行",Toast.LENGTH_LONG).show();
            }
        }
    }

    private void render(){
        boolean active=MicService.active, ready=pending!=null;
        String info=MicService.status;
        boolean failed=!active&&(info.contains("失败")||info.contains("证书")||info.contains("权限")||info.contains("通知")||info.contains("中断"));
        device.setText(active?MicService.destination:ready?pending:"小双语音  /  本地识别");
        headline.setText(active?(MicService.recording?"正在录音":info.contains("重连")?"重连中":info.startsWith("正在连接")?"连接中":"已待命"):
            ready?"等待确认":failed?"连接未完成":"等待配对");
        status.setText(active?info:ready?"请核对上方连接目标，确认后启用麦克风。":failed?info:"支持 USB 直连、局域网和蓝牙串口。");
        int color=active?(MicService.recording?0xffb42345:info.contains("重连")?0xffb45309:0xff087568):accent;
        ((GradientDrawable)card.getBackground()).setColor(color);
        disconnect.setVisibility(active?View.VISIBLE:View.GONE);
        connect.setVisibility(active?View.GONE:View.VISIBLE);
        enableButton.setVisibility(ready?View.VISIBLE:View.GONE);
        boolean exempt=isBatteryExempt();
        keepAliveText.setText(exempt
            ?"✓ 已豁免电池优化，搭配 Wi-Fi/CPU 锁屏保活与断线自动重连；在国产机型上建议再把本应用锁定在后台任务栏。"
            :"为避免锁屏后系统休眠断网，建议允许本应用忽略电池优化，并在多任务栏加锁。");
        keepAliveButton.setVisibility(exempt?View.GONE:View.VISIBLE);
        if(!active&&!ready&&pairing.length()>0)status.setText("配对码无效或不完整，请重新粘贴。");
    }

    @Override protected void onNewIntent(Intent intent) { super.onNewIntent(intent); receive(intent); }
    private void receive(Intent intent) { if (intent != null && intent.getDataString() != null) fill(intent.getDataString()); }
    private void fill(String text) {
        try {
            Pairing.parse(text);
            pairing.setVisibility(View.GONE);
            pairing.setText(text);
        } catch (IllegalArgumentException e) { Toast.makeText(this,"无效的配对码",Toast.LENGTH_SHORT).show(); }
    }
    private void scan(){ startActivityForResult(new Intent(this, ScanActivity.class), 12); }
    @Override protected void onActivityResult(int request,int result,Intent data) {
        super.onActivityResult(request,result,data);
        if (request==12 && result==RESULT_OK && data!=null) fill(data.getStringExtra("pair"));
    }
    @Override public void onRequestPermissionsResult(int request,String[] permissions,int[] results) {
        super.onRequestPermissionsResult(request,permissions,results);
        if(request==10 && results.length>0 && results[0]==PackageManager.PERMISSION_GRANTED) scan();
        if(request==11) Toast.makeText(this,"请确认权限后，再点一次启用。",Toast.LENGTH_SHORT).show();
    }
    private void enable() {
        final String value = pairing.getText().toString().trim();
        final Pairing parsed;
        try { parsed = Pairing.parse(value); }
        catch(IllegalArgumentException e){ Toast.makeText(this,"请扫描或粘贴有效配对码。",Toast.LENGTH_SHORT).show();return; }
        ArrayList<String> missing = new ArrayList<>();
        if(checkSelfPermission(Manifest.permission.RECORD_AUDIO)!=PackageManager.PERMISSION_GRANTED) missing.add(Manifest.permission.RECORD_AUDIO);
        if(Build.VERSION.SDK_INT>=33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)!=PackageManager.PERMISSION_GRANTED)
            missing.add(Manifest.permission.POST_NOTIFICATIONS);
        if(parsed.serial() && Build.VERSION.SDK_INT>=31 && checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT)!=PackageManager.PERMISSION_GRANTED)
            missing.add(Manifest.permission.BLUETOOTH_CONNECT);
        if(!missing.isEmpty()) { requestPermissions(missing.toArray(new String[0]),11);return; }
        if(!getSystemService(android.app.NotificationManager.class).areNotificationsEnabled()){
            Toast.makeText(this,"请在系统设置中允许本应用显示通知，以便随时断开。",Toast.LENGTH_LONG).show();return;
        }
        if(parsed.serial()){
            try {
                var manager=getSystemService(android.bluetooth.BluetoothManager.class);
                var adapter=manager==null?null:manager.getAdapter();
                if(adapter==null||!adapter.isEnabled()){
                    Toast.makeText(this,"请先开启手机蓝牙",Toast.LENGTH_LONG).show();return;
                }
                var devices=new ArrayList<>(adapter.getBondedDevices());
                if(devices.isEmpty()){
                    Toast.makeText(this,"请先在手机系统蓝牙中配对串口适配器",Toast.LENGTH_LONG).show();return;
                }
                String[] labels=new String[devices.size()];
                for(int i=0;i<labels.length;i++) labels[i]=devices.get(i).getName()+" · "+devices.get(i).getAddress();
                new android.app.AlertDialog.Builder(this).setTitle("选择已配对的串口适配器")
                    .setItems(labels,(d,i)->confirm(parsed,value,devices.get(i).getAddress()))
                    .setNegativeButton("取消",null).show();
            }catch(SecurityException e){Toast.makeText(this,"请允许连接附近设备",Toast.LENGTH_LONG).show();}
            return;
        }
        confirm(parsed,value,null);
    }
    private void confirm(Pairing parsed,String value,String address){
        new android.app.AlertDialog.Builder(this).setTitle("启用到 " + parsed.title())
            .setMessage("仅在与此电脑配对时使用；锁屏也能响应，通知中可随时断开。")
            .setNegativeButton("取消",null).setPositiveButton("启用",(dialog,which)->{
                try {
                    startForegroundService(new Intent(this,MicService.class).putExtra("pair",value).putExtra("device",address));
                    pairing.setVisibility(View.GONE);pairing.setText("");
                } catch(RuntimeException e) {Toast.makeText(this,"启动失败，请保持手机解锁并再次启用。",Toast.LENGTH_LONG).show();}
            }).show();
    }
    @Override protected void onResume(){super.onResume();handler.post(refresh);}
    @Override protected void onPause(){handler.removeCallbacks(refresh);super.onPause();}
}
