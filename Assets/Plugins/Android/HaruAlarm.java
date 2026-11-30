package com.haru.alarm;

import android.app.Activity;
import android.app.AlarmManager;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.media.AudioAttributes;
import android.media.RingtoneManager;
import android.net.Uri;
import android.os.Build;
import android.provider.Settings;
import android.util.Log;

import java.util.Calendar;

/**
 * 요일 반복 알람의 핵심 로직 (Unity 와 무관하게 동작합니다).
 *
 * - Unity 가 sync() 로 7개 요일(월~일) 설정을 넘기면 SharedPreferences 에 저장하고
 *   AlarmManager.setAlarmClock() 으로 다음 울릴 시각을 OS 에 등록합니다.
 * - 앱이 종료(최근 앱에서 스와이프)돼도, 재부팅해도 HaruAlarmReceiver 가
 *   저장된 설정으로 다시 등록하므로 Unity 가 실행되지 않아도 울립니다.
 * - 울릴 때는 반복음(FLAG_INSISTENT) + 전체 화면 알림(HaruAlarmActivity)을 띄우고,
 *   사용자가 "끄기" 또는 "5분 뒤 다시"를 누를 때까지 계속 울립니다.
 */
public final class HaruAlarm {
    static final String TAG = "HaruAlarm";

    static final String PREFS = "haru_weekly_alarm";
    static final String KEY_SPEC = "spec";

    static final String ACTION_FIRE = "com.haru.alarm.FIRE";
    static final String ACTION_DISMISS = "com.haru.alarm.DISMISS";
    static final String ACTION_SNOOZE = "com.haru.alarm.SNOOZE";

    static final String EXTRA_DAY = "day";        // 월=0 … 일=6, 스누즈/테스트는 -1
    static final String EXTRA_LABEL = "label";

    static final String CHANNEL_ID = "haru_alarm_ring_v1";
    static final int RING_NOTIFICATION_ID = 77001;

    static final int REQ_DAY_BASE = 7100;   // 7100 ~ 7106
    static final int REQ_SNOOZE = 7200;
    static final int REQ_TEST = 7300;
    static final int REQ_SHOW = 7400;
    static final int REQ_FULLSCREEN = 7500;
    static final int REQ_ACTION_DISMISS = 7501;
    static final int REQ_ACTION_SNOOZE = 7502;

    public static final int SNOOZE_MINUTES = 5;
    static final long RING_TIMEOUT_MS = 10L * 60L * 1000L;   // 10분 동안 아무것도 안 누르면 자동으로 멈춤

    static final String[] DAY_NAMES = {"월", "화", "수", "목", "금", "토", "일"};

    private HaruAlarm() {}

    // ───────────────────────── Unity 에서 부르는 함수 ─────────────────────────

    /**
     * 7개 알람 칸(월~일) 설정 저장 + 다시 예약.
     * spec 형식: "켜짐(1/0),울리는요일(월=0),시,분;" × 7
     * 예) 월요일 수업용 알람이 전날 밤에 울려야 하면 칸은 월(0)이지만 울리는 요일은 일(6).
     */
    public static void sync(Context ctx, String spec) {
        Context app = ctx.getApplicationContext();
        prefs(app).edit().putString(KEY_SPEC, spec == null ? "" : spec).apply();
        rescheduleAll(app);
    }

    /** 다음에 울릴 시각 (epoch ms). 예약된 알람이 없으면 0. */
    public static long nextTriggerMillis(Context ctx) {
        int[][] days = load(ctx.getApplicationContext());
        long now = System.currentTimeMillis();
        long best = 0;
        for (int d = 0; d < 7; d++) {
            if (days[d][0] != 1) continue;
            long t = nextOccurrence(days[d][1], days[d][2], days[d][3], now);
            if (best == 0 || t < best) best = t;
        }
        return best;
    }

    /** seconds 초 뒤 테스트 알람 (실제 알람과 똑같이 울림). */
    public static void scheduleTest(Context ctx, int seconds) {
        Context app = ctx.getApplicationContext();
        long at = System.currentTimeMillis() + Math.max(3, seconds) * 1000L;
        setAlarm(app, at, REQ_TEST, -1, "테스트 알람");
    }

    public static boolean canScheduleExact(Context ctx) {
        if (Build.VERSION.SDK_INT < 31) return true;
        AlarmManager am = (AlarmManager) ctx.getSystemService(Context.ALARM_SERVICE);
        return am != null && am.canScheduleExactAlarms();
    }

    public static boolean canUseFullScreen(Context ctx) {
        if (Build.VERSION.SDK_INT < 34) return true;
        NotificationManager nm = (NotificationManager) ctx.getSystemService(Context.NOTIFICATION_SERVICE);
        return nm != null && nm.canUseFullScreenIntent();
    }

    public static boolean notificationsEnabled(Context ctx) {
        NotificationManager nm = (NotificationManager) ctx.getSystemService(Context.NOTIFICATION_SERVICE);
        return nm == null || Build.VERSION.SDK_INT < 24 || nm.areNotificationsEnabled();
    }

    public static boolean ignoringBatteryOptimizations(Context ctx) {
        if (Build.VERSION.SDK_INT < 23) return true;
        android.os.PowerManager pm = (android.os.PowerManager) ctx.getSystemService(Context.POWER_SERVICE);
        return pm == null || pm.isIgnoringBatteryOptimizations(ctx.getPackageName());
    }

    public static void openExactAlarmSettings(Activity a) {
        if (Build.VERSION.SDK_INT < 31) return;
        openSettings(a, "android.settings.REQUEST_SCHEDULE_EXACT_ALARM", true);
    }

    public static void openFullScreenSettings(Activity a) {
        if (Build.VERSION.SDK_INT < 34) return;
        openSettings(a, "android.settings.MANAGE_APP_USE_FULL_SCREEN_INTENT", true);
    }

    public static void openNotificationSettings(Activity a) {
        if (Build.VERSION.SDK_INT >= 26) {
            Intent i = new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS);
            i.putExtra(Settings.EXTRA_APP_PACKAGE, a.getPackageName());
            if (tryStart(a, i)) return;
        }
        openAppDetails(a);
    }

    /** 배터리 최적화 목록 화면 (삼성: 여기서 '제한 없음'으로 바꾸도록 안내) */
    public static void openBatterySettings(Activity a) {
        if (Build.VERSION.SDK_INT >= 23 && tryStart(a, new Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS)))
            return;
        openAppDetails(a);
    }

    // ───────────────────────── 예약 ─────────────────────────

    /** 저장된 설정으로 7개 요일 알람을 모두 다시 등록 (켜진 요일만). */
    static void rescheduleAll(Context ctx) {
        rescheduleAll(ctx, 0L);
    }

    /** skipMs: 방금 울린 알람을 같은 시각으로 다시 잡지 않도록 지금부터 이만큼은 건너뜀 */
    static void rescheduleAll(Context ctx, long skipMs) {
        int[][] days = load(ctx);
        long now = System.currentTimeMillis() + skipMs;
        for (int d = 0; d < 7; d++) {
            cancel(ctx, REQ_DAY_BASE + d, d);
            if (days[d][0] != 1) continue;
            long at = nextOccurrence(days[d][1], days[d][2], days[d][3], now);
            String label = days[d][1] == d ? DAY_NAMES[d] + "요일 알람" : DAY_NAMES[d] + "요일 수업 알람 (전날)";
            setAlarm(ctx, at, REQ_DAY_BASE + d, d, label);
        }
    }

    static void scheduleSnooze(Context ctx) {
        long at = System.currentTimeMillis() + SNOOZE_MINUTES * 60L * 1000L;
        setAlarm(ctx, at, REQ_SNOOZE, -1, "다시 알림");
    }

    /** day(월=0) 요일 hh:mm 의 다음 시각. now 와 같거나 이전이면 다음 주. */
    static long nextOccurrence(int day, int hour, int minute, long now) {
        int calDow = (day + 1) % 7 + 1;   // 월=0 → Calendar.MONDAY(2) … 일=6 → Calendar.SUNDAY(1)
        Calendar c = Calendar.getInstance();
        c.setTimeInMillis(now);
        c.set(Calendar.HOUR_OF_DAY, hour);
        c.set(Calendar.MINUTE, minute);
        c.set(Calendar.SECOND, 0);
        c.set(Calendar.MILLISECOND, 0);
        int diff = (calDow - c.get(Calendar.DAY_OF_WEEK) + 7) % 7;
        c.add(Calendar.DAY_OF_YEAR, diff);
        if (c.getTimeInMillis() <= now) c.add(Calendar.DAY_OF_YEAR, 7);
        return c.getTimeInMillis();
    }

    static void setAlarm(Context ctx, long at, int requestCode, int day, String label) {
        AlarmManager am = (AlarmManager) ctx.getSystemService(Context.ALARM_SERVICE);
        if (am == null) return;
        PendingIntent op = firePendingIntent(ctx, requestCode, day, label);
        try {
            if (canScheduleExact(ctx)) {
                // 시계 앱 알람과 같은 방식: 절전(Doze) 중에도 정확히 울림
                AlarmManager.AlarmClockInfo info = new AlarmManager.AlarmClockInfo(at, showPendingIntent(ctx));
                am.setAlarmClock(info, op);
            } else if (Build.VERSION.SDK_INT >= 23) {
                // 정확한 알람 권한이 없으면 몇 분 늦을 수 있는 방식으로라도 예약
                am.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, at, op);
            } else {
                am.set(AlarmManager.RTC_WAKEUP, at, op);
            }
            Log.i(TAG, "예약 " + label + " @ " + new java.util.Date(at));
        } catch (SecurityException e) {
            Log.w(TAG, "정확한 알람 권한 없음, 일반 예약으로 대체: " + e.getMessage());
            if (Build.VERSION.SDK_INT >= 23) am.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, at, op);
            else am.set(AlarmManager.RTC_WAKEUP, at, op);
        }
    }

    static void cancel(Context ctx, int requestCode, int day) {
        AlarmManager am = (AlarmManager) ctx.getSystemService(Context.ALARM_SERVICE);
        if (am == null) return;
        am.cancel(firePendingIntent(ctx, requestCode, day, ""));
    }

    static int immutable() {
        return Build.VERSION.SDK_INT >= 23 ? PendingIntent.FLAG_IMMUTABLE : 0;
    }

    static PendingIntent firePendingIntent(Context ctx, int requestCode, int day, String label) {
        Intent i = new Intent(ctx, HaruAlarmReceiver.class);
        i.setAction(ACTION_FIRE);
        i.putExtra(EXTRA_DAY, day);
        i.putExtra(EXTRA_LABEL, label);
        return PendingIntent.getBroadcast(ctx, requestCode, i, PendingIntent.FLAG_UPDATE_CURRENT | immutable());
    }

    // 상태바 알람 아이콘을 눌렀을 때 앱 열기
    static PendingIntent showPendingIntent(Context ctx) {
        Intent launch = ctx.getPackageManager().getLaunchIntentForPackage(ctx.getPackageName());
        if (launch == null) launch = new Intent();
        launch.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        return PendingIntent.getActivity(ctx, REQ_SHOW, launch, PendingIntent.FLAG_UPDATE_CURRENT | immutable());
    }

    // ───────────────────────── 울리기 ─────────────────────────

    static void ensureChannel(Context ctx) {
        if (Build.VERSION.SDK_INT < 26) return;
        NotificationManager nm = (NotificationManager) ctx.getSystemService(Context.NOTIFICATION_SERVICE);
        if (nm == null || nm.getNotificationChannel(CHANNEL_ID) != null) return;

        NotificationChannel ch = new NotificationChannel(CHANNEL_ID, "알람", NotificationManager.IMPORTANCE_HIGH);
        ch.setDescription("요일별 알람이 울릴 때 사용해요.");
        AudioAttributes attrs = new AudioAttributes.Builder()
                .setUsage(AudioAttributes.USAGE_ALARM)
                .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
                .build();
        ch.setSound(alarmSound(), attrs);
        ch.enableVibration(true);
        ch.setVibrationPattern(new long[]{0, 800, 600, 800, 600});
        ch.setLockscreenVisibility(Notification.VISIBILITY_PUBLIC);
        ch.setBypassDnd(true);   // 사용자가 방해 금지 예외를 허용했을 때만 적용됨
        nm.createNotificationChannel(ch);
    }

    static Uri alarmSound() {
        Uri u = RingtoneManager.getDefaultUri(RingtoneManager.TYPE_ALARM);
        if (u == null) u = RingtoneManager.getDefaultUri(RingtoneManager.TYPE_RINGTONE);
        if (u == null) u = RingtoneManager.getDefaultUri(RingtoneManager.TYPE_NOTIFICATION);
        return u;
    }

    /** 반복음 + 전체 화면 알림을 띄웁니다. 끄기/스누즈를 누를 때까지(최대 10분) 계속 울립니다. */
    static void startRinging(Context ctx, String label) {
        ensureChannel(ctx);
        NotificationManager nm = (NotificationManager) ctx.getSystemService(Context.NOTIFICATION_SERVICE);
        if (nm == null) return;

        String time = new java.text.SimpleDateFormat("HH:mm", java.util.Locale.KOREA).format(new java.util.Date());
        if (label == null || label.isEmpty()) label = "알람";

        Intent full = new Intent(ctx, HaruAlarmActivity.class);
        full.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_NO_USER_ACTION);
        full.putExtra(EXTRA_LABEL, label);
        PendingIntent fullPi = PendingIntent.getActivity(ctx, REQ_FULLSCREEN, full,
                PendingIntent.FLAG_UPDATE_CURRENT | immutable());

        PendingIntent dismissPi = actionPendingIntent(ctx, ACTION_DISMISS, REQ_ACTION_DISMISS);
        PendingIntent snoozePi = actionPendingIntent(ctx, ACTION_SNOOZE, REQ_ACTION_SNOOZE);

        Notification.Builder b = Build.VERSION.SDK_INT >= 26
                ? new Notification.Builder(ctx, CHANNEL_ID)
                : new Notification.Builder(ctx);
        b.setSmallIcon(android.R.drawable.ic_lock_idle_alarm)
                .setContentTitle(time + " · " + label)
                .setContentText("끄기를 누를 때까지 울려요.")
                .setCategory(Notification.CATEGORY_ALARM)
                .setOngoing(true)
                .setAutoCancel(false)
                .setContentIntent(fullPi)
                .setFullScreenIntent(fullPi, true)
                .addAction(0, "끄기", dismissPi)
                .addAction(0, SNOOZE_MINUTES + "분 뒤 다시", snoozePi);
        if (Build.VERSION.SDK_INT >= 21) b.setVisibility(Notification.VISIBILITY_PUBLIC);
        if (Build.VERSION.SDK_INT >= 26) b.setTimeoutAfter(RING_TIMEOUT_MS);
        if (Build.VERSION.SDK_INT < 26) {
            b.setPriority(Notification.PRIORITY_MAX);
            b.setSound(alarmSound(), android.media.AudioManager.STREAM_ALARM);
            b.setVibrate(new long[]{0, 800, 600, 800, 600});
        }

        Notification n = b.build();
        n.flags |= Notification.FLAG_INSISTENT;   // 소리·진동 반복
        try {
            nm.notify(RING_NOTIFICATION_ID, n);
        } catch (SecurityException e) {
            Log.w(TAG, "알림 권한이 없어 알람을 띄우지 못했어요: " + e.getMessage());
        }
    }

    static void stopRinging(Context ctx) {
        NotificationManager nm = (NotificationManager) ctx.getSystemService(Context.NOTIFICATION_SERVICE);
        if (nm != null) nm.cancel(RING_NOTIFICATION_ID);
    }

    static PendingIntent actionPendingIntent(Context ctx, String action, int requestCode) {
        Intent i = new Intent(ctx, HaruAlarmReceiver.class);
        i.setAction(action);
        return PendingIntent.getBroadcast(ctx, requestCode, i, PendingIntent.FLAG_UPDATE_CURRENT | immutable());
    }

    // ───────────────────────── 저장값 ─────────────────────────

    static SharedPreferences prefs(Context ctx) {
        return ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
    }

    /** [칸][켜짐, 울리는요일, 시, 분] */
    static int[][] load(Context ctx) {
        int[][] days = new int[7][4];
        String spec = prefs(ctx).getString(KEY_SPEC, "");
        if (spec == null || spec.isEmpty()) return days;
        String[] parts = spec.split(";");
        for (int d = 0; d < 7 && d < parts.length; d++) {
            String[] f = parts[d].split(",");
            if (f.length < 4) continue;
            try {
                days[d][0] = Integer.parseInt(f[0].trim());
                days[d][1] = clamp(Integer.parseInt(f[1].trim()), 0, 6);
                days[d][2] = clamp(Integer.parseInt(f[2].trim()), 0, 23);
                days[d][3] = clamp(Integer.parseInt(f[3].trim()), 0, 59);
            } catch (NumberFormatException ignored) {
                days[d][0] = 0;
            }
        }
        return days;
    }

    static int clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

    // ───────────────────────── 설정 화면 열기 ─────────────────────────

    static void openSettings(Activity a, String action, boolean withPackage) {
        Intent i = new Intent(action);
        if (withPackage) i.setData(Uri.parse("package:" + a.getPackageName()));
        if (!tryStart(a, i)) openAppDetails(a);
    }

    static void openAppDetails(Activity a) {
        Intent i = new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS);
        i.setData(Uri.parse("package:" + a.getPackageName()));
        tryStart(a, i);
    }

    static boolean tryStart(Activity a, Intent i) {
        try {
            a.startActivity(i);
            return true;
        } catch (Exception e) {
            Log.w(TAG, "설정 화면 열기 실패: " + i.getAction());
            return false;
        }
    }
}
