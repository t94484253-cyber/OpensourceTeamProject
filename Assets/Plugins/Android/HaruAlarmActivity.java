package com.haru.alarm;

import android.app.Activity;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.os.Build;
import android.os.Bundle;
import android.view.Gravity;
import android.view.View;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;

/**
 * 잠금 화면 위에 뜨는 알람 화면. (Unity 화면과 별개, 레이아웃 파일 없이 코드로 만듭니다)
 * 소리는 알림(FLAG_INSISTENT)이 내고, 이 화면의 버튼은 그 알림을 끄거나 미룹니다.
 */
public class HaruAlarmActivity extends Activity {
    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);

        if (Build.VERSION.SDK_INT >= 27) {
            setShowWhenLocked(true);
            setTurnScreenOn(true);
        } else {
            getWindow().addFlags(WindowManager.LayoutParams.FLAG_SHOW_WHEN_LOCKED
                    | WindowManager.LayoutParams.FLAG_TURN_SCREEN_ON);
        }
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);

        String label = getIntent() != null ? getIntent().getStringExtra(HaruAlarm.EXTRA_LABEL) : null;
        if (label == null || label.isEmpty()) label = "알람";

        float dp = getResources().getDisplayMetrics().density;

        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setGravity(Gravity.CENTER);
        root.setBackgroundColor(Color.parseColor("#2457D6"));
        int pad = (int) (28 * dp);
        root.setPadding(pad, pad, pad, pad);

        TextView time = new TextView(this);
        time.setText(new SimpleDateFormat("HH:mm", Locale.KOREA).format(new Date()));
        time.setTextColor(Color.WHITE);
        time.setTextSize(72);
        time.setGravity(Gravity.CENTER);
        root.addView(time);

        TextView title = new TextView(this);
        title.setText(label);
        title.setTextColor(Color.parseColor("#DCE5FF"));
        title.setTextSize(22);
        title.setGravity(Gravity.CENTER);
        title.setPadding(0, (int) (8 * dp), 0, (int) (48 * dp));
        root.addView(title);

        Button dismiss = makeButton("끄기", Color.WHITE, Color.parseColor("#2457D6"), dp);
        dismiss.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                HaruAlarm.stopRinging(getApplicationContext());
                finishAndForget();
            }
        });
        root.addView(dismiss, buttonParams(dp));

        Button snooze = makeButton(HaruAlarm.SNOOZE_MINUTES + "분 뒤 다시 알림",
                Color.parseColor("#1B3FA0"), Color.WHITE, dp);
        snooze.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                HaruAlarm.stopRinging(getApplicationContext());
                HaruAlarm.scheduleSnooze(getApplicationContext());
                finishAndForget();
            }
        });
        LinearLayout.LayoutParams lp = buttonParams(dp);
        lp.topMargin = (int) (14 * dp);
        root.addView(snooze, lp);

        setContentView(root);
    }

    Button makeButton(String text, int bg, int fg, float dp) {
        Button b = new Button(this);
        b.setText(text);
        b.setTextColor(fg);
        b.setTextSize(20);
        b.setAllCaps(false);
        GradientDrawable shape = new GradientDrawable();
        shape.setColor(bg);
        shape.setCornerRadius(20 * dp);
        b.setBackground(shape);
        return b;
    }

    LinearLayout.LayoutParams buttonParams(float dp) {
        return new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, (int) (64 * dp));
    }

    void finishAndForget() {
        if (Build.VERSION.SDK_INT >= 21) finishAndRemoveTask();
        else finish();
    }

    // 뒤로가기는 화면만 닫고 알람(알림)은 계속 울림 → 알림의 끄기 버튼으로 끌 수 있음
}
