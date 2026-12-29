package com.focuspet.notifications;

import android.Manifest;
import android.app.Activity;
import android.app.AlarmManager;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.os.Build;
import android.os.SystemClock;
import android.provider.Settings;
import android.util.Log;
import java.util.UUID;

/**
 * OS delivery adapter invoked through Godot's built-in JavaClassWrapper.
 * No game profile, session transitions, currency, XP, or claims are read or written here.
 * Receiver and API calls run in the default app process; synchronize the tiny alarm metadata.
 */
public final class FocusNotificationBridge {
    private static final String TAG = "FocusPetReminder";
    private static final String PREFS = "focuspet_notification_delivery";
    private static final String CHANNEL = "focus_completion";
    private static final String RUNNING_CHANNEL = "focus_running";
    private static final String ACTION = "com.focuspet.notifications.COMPLETE";
    private static final int NOTIFICATION_ID = 2201;
    private static final int RUNNING_NOTIFICATION_ID = 2200;
    private static final int REQUEST_PERMISSION = 2202;
    private static final int OFF = 0, BEST_EFFORT = 1, EXACT = 2, ERROR = -1;

    private FocusNotificationBridge() {}

    private static SharedPreferences prefs(Context context) {
        return context.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
    }

    private static AlarmToken read(Context context) {
        SharedPreferences p = prefs(context);
        String session = p.getString("session", null), generation = p.getString("generation", null);
        if (session == null || generation == null) return null;
        return new AlarmToken(session, generation, p.getLong("due", -1L), p.getInt("mode", OFF));
    }

    private static boolean save(Context context, AlarmToken token) {
        return prefs(context).edit()
            .putString("session", token.session).putString("generation", token.generation)
            .putLong("due", token.due).putInt("mode", token.mode).commit();
    }

    private static PendingIntent pending(Context context, String generation, boolean create) {
        Intent i = new Intent(context, FocusCompletionReceiver.class);
        i.setAction(ACTION);
        i.setData(Uri.parse("focuspet://completion/" + generation));
        return PendingIntent.getBroadcast(context, 0, i, PendingIntent.FLAG_IMMUTABLE |
            PendingIntent.FLAG_ONE_SHOT | (create ? PendingIntent.FLAG_UPDATE_CURRENT : PendingIntent.FLAG_NO_CREATE));
    }

    private static void removeAlarm(Context context, AlarmToken old) {
        if (old == null) return;
        PendingIntent pi = pending(context, old.generation, false);
        if (pi == null) return;
        context.getSystemService(AlarmManager.class).cancel(pi);
        pi.cancel();
    }

    private static void cancelPosted(Context context) {
        NotificationManager manager = context.getSystemService(NotificationManager.class);
        manager.cancel(NOTIFICATION_ID);
        manager.cancel(RUNNING_NOTIFICATION_ID);
    }

    private static void channel(Context context) {
        if (Build.VERSION.SDK_INT >= 26) {
            NotificationChannel c = new NotificationChannel(CHANNEL, "Focus completion",
                NotificationManager.IMPORTANCE_DEFAULT);
            c.setDescription("Reminders when a focus session reaches its planned end.");
            NotificationManager manager = context.getSystemService(NotificationManager.class);
            manager.createNotificationChannel(c);
            NotificationChannel running = new NotificationChannel(RUNNING_CHANNEL, "Focus timer",
                NotificationManager.IMPORTANCE_LOW);
            running.setDescription("Countdown or paused status for the active focus session.");
            manager.createNotificationChannel(running);
        }
    }

    /** 0 off, 1 best effort, 2 exact alarm permitted, -1 platform failure. */
    public static int mode(Context context) {
        try {
            if (Build.VERSION.SDK_INT >= 33 &&
                context.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED)
                return OFF;
            NotificationManager manager = context.getSystemService(NotificationManager.class);
            if (!manager.areNotificationsEnabled()) return OFF;
            if (Build.VERSION.SDK_INT >= 26) {
                NotificationChannel c = manager.getNotificationChannel(CHANNEL);
                if (c != null && c.getImportance() == NotificationManager.IMPORTANCE_NONE) return OFF;
            }
            return Build.VERSION.SDK_INT < 31 ||
                context.getSystemService(AlarmManager.class).canScheduleExactAlarms() ? EXACT : BEST_EFFORT;
        } catch (RuntimeException e) {
            Log.w(TAG, "Notification capability unavailable", e);
            return ERROR;
        }
    }

    /** Invoked only by the explicit in-app button. Do not request permission on a timer tick. */
    public static void requestNotifications(Activity activity) {
        activity.runOnUiThread(() -> {
            try {
                channel(activity);
                if (Build.VERSION.SDK_INT >= 33 &&
                    activity.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) {
                    // A declined request is not repeated automatically. A later deliberate tap
                    // can open app settings if the system will no longer show the dialog.
                    SharedPreferences choice = activity.getSharedPreferences("focuspet_notification_permission", Context.MODE_PRIVATE);
                    if (choice.getBoolean("asked", false) &&
                        !activity.shouldShowRequestPermissionRationale(Manifest.permission.POST_NOTIFICATIONS)) {
                        activity.startActivity(new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS)
                            .putExtra(Settings.EXTRA_APP_PACKAGE, activity.getPackageName()));
                    } else {
                        choice.edit().putBoolean("asked", true).apply();
                        activity.requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, REQUEST_PERMISSION);
                    }
                } else {
                    // Already granted: let the user manage or disable reminders via Android itself.
                    Intent settings = Build.VERSION.SDK_INT >= 26
                        ? new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, activity.getPackageName())
                        : new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:" + activity.getPackageName()));
                    activity.startActivity(settings);
                }
            } catch (RuntimeException e) { Log.w(TAG, "Notification request unavailable", e); }
        });
    }

    /** Explicit system settings button only; never grants or bypasses special access. */
    public static void requestExact(Activity activity) {
        if (Build.VERSION.SDK_INT < 31) return;
        activity.runOnUiThread(() -> {
            try {
                if (!activity.getSystemService(AlarmManager.class).canScheduleExactAlarms()) {
                    activity.startActivity(new Intent(Settings.ACTION_REQUEST_SCHEDULE_EXACT_ALARM,
                        Uri.parse("package:" + activity.getPackageName())));
                }
            } catch (RuntimeException e) { Log.w(TAG, "Exact reminder settings unavailable", e); }
        });
    }

    public static synchronized int cancel(Context context) {
        try {
            AlarmToken old = read(context);
            // Invalidate the delivery token before cancelling OS work.
            boolean invalidated = old == null || prefs(context).edit().clear().commit();
            removeAlarm(context, old);
            cancelPosted(context);
            return invalidated ? OFF : ERROR;
        } catch (RuntimeException e) {
            Log.w(TAG, "Could not cancel reminder", e);
            return ERROR;
        }
    }

    public static synchronized int schedule(Context context, String session, long remaining) {
        AlarmToken fresh = null;
        try {
            UUID.fromString(session);
            long due = AlarmToken.deadline(SystemClock.elapsedRealtime(), remaining);
            int mode = mode(context);
            if (mode <= OFF) { cancel(context); return mode; }
            channel(context);
            AlarmToken old = read(context);
            // Idempotent synchronization: repeated lifecycle callbacks must not postpone a deadline.
            if (old != null && old.matches(session, due, mode) && pending(context, old.generation, false) != null)
                return mode;
            if (cancel(context) == ERROR) return ERROR;
            fresh = new AlarmToken(session, UUID.randomUUID().toString(), due, mode);
            if (!save(context, fresh)) return ERROR;
            AlarmManager manager = context.getSystemService(AlarmManager.class);
            PendingIntent pi = pending(context, fresh.generation, true);
            if (mode == EXACT) {
                try {
                    manager.setExactAndAllowWhileIdle(AlarmManager.ELAPSED_REALTIME_WAKEUP, due, pi);
                    showTimer(context, remaining, false);
                    return EXACT;
                } catch (SecurityException denied) {
                    // Permission can be revoked between checking and dispatching.
                    fresh = new AlarmToken(session, fresh.generation, due, BEST_EFFORT);
                    if (!save(context, fresh)) { pi.cancel(); return ERROR; }
                    mode = BEST_EFFORT;
                }
            }
            manager.setAndAllowWhileIdle(AlarmManager.ELAPSED_REALTIME_WAKEUP, due, pi);
            showTimer(context, remaining, false);
            return mode;
        } catch (RuntimeException e) {
            Log.w(TAG, "Could not schedule reminder", e);
            if (fresh != null) cancel(context);
            return ERROR;
        }
    }

    /** Preserve the original paused status without an active completion alarm. */
    public static synchronized int showPaused(Context context, long remaining) {
        try {
            AlarmToken.deadline(SystemClock.elapsedRealtime(), remaining); // validate bounded duration
            AlarmToken old = read(context);
            boolean invalidated = old == null || prefs(context).edit().clear().commit();
            removeAlarm(context, old);
            context.getSystemService(NotificationManager.class).cancel(NOTIFICATION_ID);
            if (!invalidated) return ERROR;
            int mode = mode(context);
            if (mode <= OFF) { cancelPosted(context); return mode; }
            channel(context);
            showTimer(context, remaining, true);
            return mode;
        } catch (RuntimeException e) {
            Log.w(TAG, "Paused notification unavailable", e);
            return ERROR;
        }
    }

    private static PendingIntent openApp(Context context) {
        Intent launch = context.getPackageManager().getLaunchIntentForPackage(context.getPackageName());
        if (launch == null)
            launch = new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
                .setClassName(context.getPackageName(), "com.godot.game.GodotAppLauncher");
        launch.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TOP);
        return PendingIntent.getActivity(context, 0, launch,
            PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
    }

    private static void showTimer(Context context, long remaining, boolean paused) {
        try {
            Notification.Builder builder = Build.VERSION.SDK_INT >= 26
                ? new Notification.Builder(context, RUNNING_CHANNEL) : new Notification.Builder(context);
            builder.setSmallIcon(android.R.drawable.ic_lock_idle_alarm)
                .setContentTitle(paused ? "Focus paused" : "Focus in progress")
                .setContentIntent(openApp(context)).setOngoing(true).setOnlyAlertOnce(true)
                .setVisibility(Notification.VISIBILITY_PRIVATE);
            if (paused) {
                long seconds = remaining / 1000;
                builder.setContentText(String.format(java.util.Locale.US, "%02d:%02d", seconds / 60, seconds % 60))
                    .setShowWhen(false);
            } else {
                // System UI owns the countdown display; it is not our timer's source of truth.
                builder.setWhen(System.currentTimeMillis() + remaining).setShowWhen(true)
                    .setUsesChronometer(true).setChronometerCountDown(true);
                if (Build.VERSION.SDK_INT >= 26) builder.setTimeoutAfter(remaining + 15000L);
            }
            context.getSystemService(NotificationManager.class).notify(RUNNING_NOTIFICATION_ID, builder.build());
        } catch (RuntimeException e) {
            // A visual status failure does not invalidate a successfully scheduled completion alarm.
            Log.w(TAG, "Timer status unavailable", e);
        }
    }

    static synchronized void deliver(Context context, Intent intent) {
        try {
            if (!ACTION.equals(intent.getAction()) || intent.getData() == null) return;
            AlarmToken token = read(context);
            if (token == null || !token.accepts(intent.getData().getLastPathSegment(), SystemClock.elapsedRealtime()))
                return;
            // Consume before posting. Duplicate, cancelled and superseded deliveries cannot post again.
            if (!prefs(context).edit().clear().commit()) return;
            context.getSystemService(NotificationManager.class).cancel(RUNNING_NOTIFICATION_ID);
            if (mode(context) <= OFF) return;
            channel(context);
            Notification.Builder notification = Build.VERSION.SDK_INT >= 26
                ? new Notification.Builder(context, CHANNEL) : new Notification.Builder(context);
            notification.setSmallIcon(android.R.drawable.ic_lock_idle_alarm)
                .setContentTitle("Focus session complete")
                .setContentText("Open FocusPet to review your session and claim any rewards.")
                .setContentIntent(openApp(context)).setAutoCancel(true).setOnlyAlertOnce(true)
                .setVisibility(Notification.VISIBILITY_PRIVATE);
            context.getSystemService(NotificationManager.class).notify(NOTIFICATION_ID, notification.build());
        } catch (RuntimeException e) { Log.w(TAG, "Reminder delivery unavailable", e); }
    }
}
