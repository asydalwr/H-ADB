package com.hadb.helper;

import android.content.ContentProviderOperation;
import android.content.ContentResolver;
import android.content.ContentValues;
import android.database.Cursor;
import android.net.Uri;
import android.provider.CallLog;
import android.provider.ContactsContract;
import android.provider.Telephony;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.Map;

public final class DataMigrator {
    private DataMigrator() {}

    public static JSONArray exportContacts(ContentResolver cr) throws Exception {
        Map<String, JSONObject> map = new LinkedHashMap<>();
        String[] proj = {
            ContactsContract.Data.CONTACT_ID,
            ContactsContract.Data.DISPLAY_NAME,
            ContactsContract.Data.MIMETYPE,
            ContactsContract.Data.DATA1
        };
        try (Cursor c = cr.query(ContactsContract.Data.CONTENT_URI, proj, null, null, null)) {
            if (c != null) {
                int iId = c.getColumnIndex(ContactsContract.Data.CONTACT_ID);
                int iName = c.getColumnIndex(ContactsContract.Data.DISPLAY_NAME);
                int iMime = c.getColumnIndex(ContactsContract.Data.MIMETYPE);
                int iData = c.getColumnIndex(ContactsContract.Data.DATA1);

                while (c.moveToNext()) {
                    String id = c.getString(iId);
                    String name = iName >= 0 ? c.getString(iName) : "";
                    String mime = iMime >= 0 ? c.getString(iMime) : "";
                    String val = iData >= 0 ? c.getString(iData) : "";
                    if (id == null) continue;

                    JSONObject obj = map.get(id);
                    if (obj == null) {
                        obj = new JSONObject();
                        obj.put("name", name != null ? name : "");
                        obj.put("phones", new JSONArray());
                        obj.put("emails", new JSONArray());
                        obj.put("org", "");
                        map.put(id, obj);
                    }
                    if (val == null || val.isEmpty()) continue;

                    if (ContactsContract.CommonDataKinds.Phone.CONTENT_ITEM_TYPE.equals(mime)) {
                        obj.getJSONArray("phones").put(val);
                    } else if (ContactsContract.CommonDataKinds.Email.CONTENT_ITEM_TYPE.equals(mime)) {
                        obj.getJSONArray("emails").put(val);
                    } else if (ContactsContract.CommonDataKinds.Organization.CONTENT_ITEM_TYPE.equals(mime)) {
                        if (obj.optString("org").isEmpty()) obj.put("org", val);
                    }
                }
            }
        }
        JSONArray out = new JSONArray();
        for (JSONObject v : map.values()) out.put(v);
        return out;
    }

    public static int importContacts(ContentResolver cr, JSONArray items) throws Exception {
        int imported = 0;
        for (int i = 0; i < items.length(); i++) {
            JSONObject obj = items.getJSONObject(i);
            String name = obj.optString("name", "");
            JSONArray phones = obj.optJSONArray("phones");
            JSONArray emails = obj.optJSONArray("emails");
            String org = obj.optString("org", "");

            ArrayList<ContentProviderOperation> ops = new ArrayList<>();
            ops.add(ContentProviderOperation.newInsert(ContactsContract.RawContacts.CONTENT_URI)
                    .withValue(ContactsContract.RawContacts.ACCOUNT_TYPE, null)
                    .withValue(ContactsContract.RawContacts.ACCOUNT_NAME, null)
                    .build());

            if (!name.isEmpty()) {
                ops.add(ContentProviderOperation.newInsert(ContactsContract.Data.CONTENT_URI)
                        .withValueBackReference(ContactsContract.Data.RAW_CONTACT_ID, 0)
                        .withValue(ContactsContract.Data.MIMETYPE, ContactsContract.CommonDataKinds.StructuredName.CONTENT_ITEM_TYPE)
                        .withValue(ContactsContract.CommonDataKinds.StructuredName.DISPLAY_NAME, name)
                        .build());
            }

            if (phones != null) {
                for (int p = 0; p < phones.length(); p++) {
                    String num = phones.optString(p, "");
                    if (num.isEmpty()) continue;
                    ops.add(ContentProviderOperation.newInsert(ContactsContract.Data.CONTENT_URI)
                            .withValueBackReference(ContactsContract.Data.RAW_CONTACT_ID, 0)
                            .withValue(ContactsContract.Data.MIMETYPE, ContactsContract.CommonDataKinds.Phone.CONTENT_ITEM_TYPE)
                            .withValue(ContactsContract.CommonDataKinds.Phone.NUMBER, num)
                            .withValue(ContactsContract.CommonDataKinds.Phone.TYPE, ContactsContract.CommonDataKinds.Phone.TYPE_MOBILE)
                            .build());
                }
            }

            if (emails != null) {
                for (int e = 0; e < emails.length(); e++) {
                    String mail = emails.optString(e, "");
                    if (mail.isEmpty()) continue;
                    ops.add(ContentProviderOperation.newInsert(ContactsContract.Data.CONTENT_URI)
                            .withValueBackReference(ContactsContract.Data.RAW_CONTACT_ID, 0)
                            .withValue(ContactsContract.Data.MIMETYPE, ContactsContract.CommonDataKinds.Email.CONTENT_ITEM_TYPE)
                            .withValue(ContactsContract.CommonDataKinds.Email.DATA, mail)
                            .build());
                }
            }

            if (!org.isEmpty()) {
                ops.add(ContentProviderOperation.newInsert(ContactsContract.Data.CONTENT_URI)
                        .withValueBackReference(ContactsContract.Data.RAW_CONTACT_ID, 0)
                        .withValue(ContactsContract.Data.MIMETYPE, ContactsContract.CommonDataKinds.Organization.CONTENT_ITEM_TYPE)
                        .withValue(ContactsContract.CommonDataKinds.Organization.COMPANY, org)
                        .build());
            }

            cr.applyBatch(ContactsContract.AUTHORITY, ops);
            imported++;
        }
        return imported;
    }

    public static JSONArray exportSms(ContentResolver cr) throws Exception {
        JSONArray out = new JSONArray();
        String[] proj = {"address", "date", "type", "read", "body"};
        try (Cursor c = cr.query(Telephony.Sms.CONTENT_URI, proj, null, null, "date ASC")) {
            if (c != null) {
                int iAddr = c.getColumnIndex("address");
                int iDate = c.getColumnIndex("date");
                int iType = c.getColumnIndex("type");
                int iRead = c.getColumnIndex("read");
                int iBody = c.getColumnIndex("body");

                while (c.moveToNext()) {
                    JSONObject o = new JSONObject();
                    o.put("address", iAddr >= 0 ? nonNull(c.getString(iAddr)) : "");
                    o.put("date", iDate >= 0 ? c.getLong(iDate) : 0L);
                    o.put("type", iType >= 0 ? c.getInt(iType) : 1);
                    o.put("read", iRead >= 0 ? c.getInt(iRead) : 1);
                    o.put("body", iBody >= 0 ? nonNull(c.getString(iBody)) : "");
                    out.put(o);
                }
            }
        }
        return out;
    }

    public static int importSms(ContentResolver cr, JSONArray items) throws Exception {
        int imported = 0;
        for (int i = 0; i < items.length(); i++) {
            JSONObject o = items.getJSONObject(i);
            ContentValues cv = new ContentValues();
            cv.put("address", o.optString("address", ""));
            cv.put("date", o.optLong("date", System.currentTimeMillis()));
            cv.put("type", o.optInt("type", 1));
            cv.put("read", o.optInt("read", 1));
            cv.put("body", o.optString("body", ""));
            Uri inserted = cr.insert(Telephony.Sms.CONTENT_URI, cv);
            if (inserted != null) imported++;
        }
        return imported;
    }

    public static JSONArray exportCalls(ContentResolver cr) throws Exception {
        JSONArray out = new JSONArray();
        String[] proj = {
            CallLog.Calls.NUMBER,
            CallLog.Calls.DATE,
            CallLog.Calls.DURATION,
            CallLog.Calls.TYPE,
            CallLog.Calls.CACHED_NAME
        };
        try (Cursor c = cr.query(CallLog.Calls.CONTENT_URI, proj, null, null, "date ASC")) {
            if (c != null) {
                int iNum = c.getColumnIndex(CallLog.Calls.NUMBER);
                int iDate = c.getColumnIndex(CallLog.Calls.DATE);
                int iDur = c.getColumnIndex(CallLog.Calls.DURATION);
                int iType = c.getColumnIndex(CallLog.Calls.TYPE);
                int iName = c.getColumnIndex(CallLog.Calls.CACHED_NAME);

                while (c.moveToNext()) {
                    JSONObject o = new JSONObject();
                    o.put("number", iNum >= 0 ? nonNull(c.getString(iNum)) : "");
                    o.put("date", iDate >= 0 ? c.getLong(iDate) : 0L);
                    o.put("duration", iDur >= 0 ? c.getLong(iDur) : 0L);
                    o.put("type", iType >= 0 ? c.getInt(iType) : CallLog.Calls.INCOMING_TYPE);
                    o.put("name", iName >= 0 ? nonNull(c.getString(iName)) : "");
                    out.put(o);
                }
            }
        }
        return out;
    }

    public static int importCalls(ContentResolver cr, JSONArray items) throws Exception {
        int imported = 0;
        for (int i = 0; i < items.length(); i++) {
            JSONObject o = items.getJSONObject(i);
            ContentValues cv = new ContentValues();
            cv.put(CallLog.Calls.NUMBER, o.optString("number", ""));
            cv.put(CallLog.Calls.DATE, o.optLong("date", System.currentTimeMillis()));
            cv.put(CallLog.Calls.DURATION, o.optLong("duration", 0L));
            cv.put(CallLog.Calls.TYPE, o.optInt("type", CallLog.Calls.INCOMING_TYPE));
            String name = o.optString("name", "");
            if (!name.isEmpty()) cv.put(CallLog.Calls.CACHED_NAME, name);
            Uri inserted = cr.insert(CallLog.Calls.CONTENT_URI, cv);
            if (inserted != null) imported++;
        }
        return imported;
    }

    private static String nonNull(String s) {
        return s == null ? "" : s;
    }
}
