package com.hextasoft.hexta_push;

import android.content.Context;
import android.content.res.Configuration;
import android.os.Build;

import java.io.File;
import java.util.HashMap;
import java.util.Map;
import java.util.TimeZone;

import io.flutter.embedding.engine.plugins.FlutterPlugin;
import io.flutter.plugin.common.MethodCall;
import io.flutter.plugin.common.MethodChannel;

/**
 * The native part of hexta_push: the phone's IANA time zone, whether it is in dark mode, and the app's cache
 * folder. Registered in every Flutter engine, including the one Firebase starts for background messages, where
 * Flutter itself can't tell light from dark (it has no view there).
 */
public final class HextaPushPlugin implements FlutterPlugin, MethodChannel.MethodCallHandler {
    private static final String CHANNEL = "com.hextasoft.hexta_push";

    private MethodChannel channel;
    private Context context;

    @Override
    public void onAttachedToEngine(FlutterPluginBinding binding) {
        context = binding.getApplicationContext();
        channel = new MethodChannel(binding.getBinaryMessenger(), CHANNEL);
        channel.setMethodCallHandler(this);
    }

    @Override
    public void onDetachedFromEngine(FlutterPluginBinding binding) {
        channel.setMethodCallHandler(null);
        channel = null;
        context = null;
    }

    @Override
    public void onMethodCall(MethodCall call, MethodChannel.Result result) {
        if ("deviceInfo".equals(call.method)) {
            Map<String, Object> info = new HashMap<>();
            info.put("timeZone", timeZone());
            info.put("isDarkMode", isDarkMode());
            File cacheDir = context == null ? null : context.getCacheDir();
            info.put("cacheDir", cacheDir == null ? null : cacheDir.getAbsolutePath());
            result.success(info);
        } else {
            result.notImplemented();
        }
    }

    /** The IANA id, such as "Asia/Kolkata". */
    private static String timeZone() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            return java.time.ZoneId.systemDefault().getId();
        }
        return TimeZone.getDefault().getID();
    }

    /** Whether the system is in dark mode (Android 10 and later; earlier versions have no system dark mode). */
    private boolean isDarkMode() {
        if (context == null) return false;
        int nightMode = context.getResources().getConfiguration().uiMode & Configuration.UI_MODE_NIGHT_MASK;
        return nightMode == Configuration.UI_MODE_NIGHT_YES;
    }
}
