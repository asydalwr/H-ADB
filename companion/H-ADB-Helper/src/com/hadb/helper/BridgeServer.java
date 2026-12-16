package com.hadb.helper;

import android.content.Context;
import android.content.pm.PackageManager;
import android.os.Build;
import android.provider.Telephony;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.BufferedWriter;
import java.io.InputStreamReader;
import java.io.OutputStreamWriter;
import java.net.InetAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.nio.charset.StandardCharsets;

public final class BridgeServer {
    public static final int PORT = 27183;

    private final MainActivity activity;
    private ServerSocket serverSocket;
    private volatile boolean running;

    public BridgeServer(MainActivity activity) {
        this.activity = activity;
    }

    public synchronized void start() {
        if (running) return;
        running = true;
        Thread t = new Thread(() -> {
            try {
                serverSocket = new ServerSocket(PORT, 16, InetAddress.getByName("127.0.0.1"));
                activity.appendStatus("Local bridge listening on 127.0.0.1:" + PORT);
                while (running) {
                    Socket client = serverSocket.accept();
                    handleClient(client);
                }
            } catch (Exception ex) {
                if (running) activity.appendStatus("Bridge error: " + ex.getMessage());
            }
        }, "HADB-Bridge");
        t.setDaemon(true);
        t.start();
    }

    public synchronized void stop() {
        running = false;
        try {
            if (serverSocket != null) serverSocket.close();
        } catch (Exception ignored) {
        }
    }

    private void handleClient(Socket client) {
        try (Socket s = client;
             BufferedReader reader = new BufferedReader(new InputStreamReader(s.getInputStream(), StandardCharsets.UTF_8));
             BufferedWriter writer = new BufferedWriter(new OutputStreamWriter(s.getOutputStream(), StandardCharsets.UTF_8))) {
            String line = reader.readLine();
            if (line == null || line.trim().isEmpty()) return;

            JSONObject resp = dispatch(new JSONObject(line));
            writer.write(resp.toString());
            writer.write("\n");
            writer.flush();
        } catch (Exception ex) {
            activity.appendStatus("Client error: " + ex.getMessage());
        }
    }

    private JSONObject dispatch(JSONObject req) {
        JSONObject res = new JSONObject();
        try {
            String cmd = req.optString("cmd", "");
            switch (cmd) {
                case "ping":
                    res.put("ok", true);
                    res.put("sdk", Build.VERSION.SDK_INT);
                    res.put("isDefaultSms", isDefaultSmsApp(activity));
                    res.put("defaultSms", Telephony.Sms.getDefaultSmsPackage(activity));
                    res.put("contactsPerm", hasPerm("android.permission.READ_CONTACTS") && hasPerm("android.permission.WRITE_CONTACTS"));
                    res.put("smsPerm", hasPerm("android.permission.READ_SMS"));
                    res.put("callsPerm", hasPerm("android.permission.READ_CALL_LOG") && hasPerm("android.permission.WRITE_CALL_LOG"));
                    break;
                case "export_contacts":
                    res.put("ok", true);
                    res.put("items", DataMigrator.exportContacts(activity.getContentResolver()));
                    break;
                case "import_contacts": {
                    JSONArray arr = req.optJSONArray("items");
                    int count = arr != null ? DataMigrator.importContacts(activity.getContentResolver(), arr) : 0;
                    res.put("ok", true);
                    res.put("imported", count);
                    break;
                }
                case "export_sms":
                    res.put("ok", true);
                    res.put("items", DataMigrator.exportSms(activity.getContentResolver()));
                    break;
                case "import_sms": {
                    if (!isDefaultSmsApp(activity)) {
                        res.put("ok", false);
                        res.put("error", "H-ADB Helper must be set as temporary Default SMS App on Target to write SMS.");
                        break;
                    }
                    JSONArray arr = req.optJSONArray("items");
                    int count = arr != null ? DataMigrator.importSms(activity.getContentResolver(), arr) : 0;
                    res.put("ok", true);
                    res.put("imported", count);
                    break;
                }
                case "export_calls":
                    res.put("ok", true);
                    res.put("items", DataMigrator.exportCalls(activity.getContentResolver()));
                    break;
                case "import_calls": {
                    JSONArray arr = req.optJSONArray("items");
                    int count = arr != null ? DataMigrator.importCalls(activity.getContentResolver(), arr) : 0;
                    res.put("ok", true);
                    res.put("imported", count);
                    break;
                }
                default:
                    res.put("ok", false);
                    res.put("error", "Unknown command: " + cmd);
                    break;
            }
        } catch (Exception ex) {
            try {
                res.put("ok", false);
                res.put("error", ex.getClass().getSimpleName() + ": " + ex.getMessage());
            } catch (Exception ignored) {
            }
        }
        return res;
    }

    private boolean hasPerm(String p) {
        if (Build.VERSION.SDK_INT < 23) return true;
        return activity.checkSelfPermission(p) == PackageManager.PERMISSION_GRANTED;
    }

    public static boolean isDefaultSmsApp(Context ctx) {
        String def = Telephony.Sms.getDefaultSmsPackage(ctx);
        return ctx.getPackageName().equals(def);
    }
}
