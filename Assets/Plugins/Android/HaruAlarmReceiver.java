package com.haru.alarm;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.util.Log;

/**
 * 알람 시각 도착 / 끄기 / 스누즈 / 재부팅·앱 업데이트·시간 변경을 처리합니다.
 * Unity 가 꺼져 있어도 OS 가 이 클래스만 깨워서 실행합니다.
 */
public class HaruAlarmReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context context, Intent intent) {
        if (intent == null || intent.getAction() == null) return;
        Context ctx = context.getApplicationContext();
        String action = intent.getAction();

        switch (action) {
            case HaruAlarm.ACTION_FIRE:
                HaruAlarm.startRinging(ctx, intent.getStringExtra(HaruAlarm.EXTRA_LABEL));
                // 요일 알람이면 다음 주 같은 요일로 다시 예약
                if (intent.getIntExtra(HaruAlarm.EXTRA_DAY, -1) >= 0) HaruAlarm.rescheduleAll(ctx, 60_000L);
                break;

            case HaruAlarm.ACTION_DISMISS:
                HaruAlarm.stopRinging(ctx);
                break;

            case HaruAlarm.ACTION_SNOOZE:
                HaruAlarm.stopRinging(ctx);
                HaruAlarm.scheduleSnooze(ctx);
                break;

            // 재부팅·앱 업데이트·시간/시간대 변경·정확한 알람 권한 변경 → 저장된 설정으로 다시 예약
            case Intent.ACTION_BOOT_COMPLETED:
            case Intent.ACTION_MY_PACKAGE_REPLACED:
            case Intent.ACTION_TIME_CHANGED:
            case Intent.ACTION_TIMEZONE_CHANGED:
            case "android.intent.action.QUICKBOOT_POWERON":
            case "android.app.action.SCHEDULE_EXACT_ALARM_PERMISSION_STATE_CHANGED":
                Log.i(HaruAlarm.TAG, "다시 예약: " + action);
                HaruAlarm.rescheduleAll(ctx);
                break;
        }
    }
}
