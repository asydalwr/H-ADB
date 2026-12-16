package com.hadb.helper;

import android.Manifest;
import android.app.Activity;
import android.app.role.RoleManager;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.os.Build;
import android.os.Bundle;
import android.provider.Telephony;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

public class MainActivity extends Activity {
    private static final int REQ_PERMS = 101;
    private static final int REQ_SMS_ROLE = 102;

    private BridgeServer bridgeServer;
    private TextView statusView;
    private String previousSmsPackage;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);

        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(Color.parseColor("#0D0F12"));
        root.setPadding(40, 56, 40, 40);

        TextView title = new TextView(this);
        title.setText("H-ADB Migration Helper");
        title.setTextColor(Color.parseColor("#F0F4F8"));
        title.setTextSize(22f);
        root.addView(title);

        TextView sub = new TextView(this);
        sub.setText("Offline loopback ADB bridge (127.0.0.1:27183) for Contacts, SMS & Call Logs");
        sub.setTextColor(Color.parseColor("#A6B0BE"));
        sub.setTextSize(13f);
        sub.setPadding(0, 8, 0, 24);
        root.addView(sub);

        Button btnPerms = makeButton("1. Grant Contacts / SMS / Call Log Permissions", "#1D4ED8");
        btnPerms.setOnClickListener(v -> requestAllPermissions());
        root.addView(btnPerms);

        Button btnSmsRole = makeButton("2. Set Temporary Default SMS App (Target Only)", "#D97706");
        btnSmsRole.setOnClickListener(v -> requestDefaultSmsRole());
        root.addView(btnSmsRole);

        Button btnRestoreSms = makeButton("3. Restore Original SMS App", "#059669");
        btnRestoreSms.setOnClickListener(v -> restoreOriginalSmsApp());
        root.addView(btnRestoreSms);

        ScrollView scroll = new ScrollView(this);
        statusView = new TextView(this);
        statusView.setTextColor(Color.parseColor("#CBD5E1"));
        statusView.setTextSize(12.5f);
        statusView.setPadding(0, 20, 0, 0);
        scroll.addView(statusView);
        root.addView(scroll);

        setContentView(root);

        previousSmsPackage = Telephony.Sms.getDefaultSmsPackage(this);
        bridgeServer = new BridgeServer(this);
        bridgeServer.start();

        if ("request_sms_role".equals(getIntent().getStringExtra("action"))) {
            requestDefaultSmsRole();
        } else {
            requestAllPermissions();
        }
        refreshStatus();
    }

    @Override
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        if (intent != null && "request_sms_role".equals(intent.getStringExtra("action"))) {
            requestDefaultSmsRole();
        }
        refreshStatus();
    }

    @Override
    protected void onDestroy() {
        if (bridgeServer != null) bridgeServer.stop();
        super.onDestroy();
    }

    private Button makeButton(String text, String hexColor) {
        Button b = new Button(this);
        b.setText(text);
        b.setAllCaps(false);
        b.setTextColor(Color.WHITE);
        b.setBackgroundColor(Color.parseColor(hexColor));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        lp.setMargins(0, 0, 0, 14);
        b.setLayoutParams(lp);
        return b;
    }

    private void requestAllPermissions() {
        if (Build.VERSION.SDK_INT >= 23) {
            requestPermissions(new String[]{
                Manifest.permission.READ_CONTACTS,
                Manifest.permission.WRITE_CONTACTS,
                Manifest.permission.READ_SMS,
                Manifest.permission.RECEIVE_SMS,
                Manifest.permission.READ_CALL_LOG,
                Manifest.permission.WRITE_CALL_LOG
            }, REQ_PERMS);
        }
    }

    private void requestDefaultSmsRole() {
        String current = Telephony.Sms.getDefaultSmsPackage(this);
        if (!getPackageName().equals(current)) previousSmsPackage = current;

        if (Build.VERSION.SDK_INT >= 29) {
            RoleManager rm = getSystemService(RoleManager.class);
            if (rm != null && rm.isRoleAvailable(RoleManager.ROLE_SMS) && !rm.isRoleHeld(RoleManager.ROLE_SMS)) {
                startActivityForResult(rm.createRequestRoleIntent(RoleManager.ROLE_SMS), REQ_SMS_ROLE);
            }
        } else {
            Intent intent = new Intent(Telephony.Sms.Intents.ACTION_CHANGE_DEFAULT);
            intent.putExtra(Telephony.Sms.Intents.EXTRA_PACKAGE_NAME, getPackageName());
            startActivityForResult(intent, REQ_SMS_ROLE);
        }
    }

    private void restoreOriginalSmsApp() {
        if (previousSmsPackage != null && !previousSmsPackage.equals(getPackageName())) {
            Intent intent = new Intent(Telephony.Sms.Intents.ACTION_CHANGE_DEFAULT);
            intent.putExtra(Telephony.Sms.Intents.EXTRA_PACKAGE_NAME, previousSmsPackage);
            startActivity(intent);
        } else {
            startActivity(new Intent(android.provider.Settings.ACTION_MANAGE_DEFAULT_APPS_SETTINGS));
        }
    }

    @Override
    public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] grantResults) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults);
        refreshStatus();
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        refreshStatus();
    }

    private void refreshStatus() {
        String defSms = Telephony.Sms.getDefaultSmsPackage(this);
        appendStatus("SDK: " + Build.VERSION.SDK_INT +
                " | Default SMS: " + defSms +
                " | Permissions OK: " + (hasPerm(Manifest.permission.READ_CONTACTS) && hasPerm(Manifest.permission.READ_SMS)));
    }

    private boolean hasPerm(String p) {
        if (Build.VERSION.SDK_INT < 23) return true;
        return checkSelfPermission(p) == PackageManager.PERMISSION_GRANTED;
    }

    public void appendStatus(String msg) {
        runOnUiThread(() -> {
            if (statusView != null) {
                statusView.setText(msg + "\n" + statusView.getText());
            }
        });
    }
}
