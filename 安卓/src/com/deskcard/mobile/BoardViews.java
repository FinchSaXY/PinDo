package com.deskcard.mobile;

import android.content.Context;
import android.content.res.ColorStateList;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.LinearLayout;
import android.widget.TextView;

/** Dimensions here are dp/sp. The view is also used at narrow widths and larger text scales. */
abstract class BoardViews extends LinearLayout {
    static final int INK = 0xff183c43, MUTED = 0xff47686c, GREEN = 0xff21756f, RED = 0xff9a3949;
    static final int LINE = 0xffbcdad8, TINT = 0xffc4eae5, PAPER = 0xfffafefd, WHITE = Color.WHITE;
    static final int MATCH = LayoutParams.MATCH_PARENT, WRAP = LayoutParams.WRAP_CONTENT;
    final MainActivity owner;

    BoardViews(MainActivity owner) {
        super(owner);
        this.owner = owner;
        setOrientation(VERTICAL);
    }

    int dp(int size) { return Math.round(size * getResources().getDisplayMetrics().density); }

    static int color(String hex, int fallback) {
        if (hex == null || !hex.matches("#[A-Fa-f0-9]{6}")) return fallback;
        return Color.parseColor(hex);
    }

    static int mix(int from, int to, float amount) {
        float a = 1 - amount;
        return Color.rgb(Math.round(Color.red(from)*a + Color.red(to)*amount),
                Math.round(Color.green(from)*a + Color.green(to)*amount),
                Math.round(Color.blue(from)*a + Color.blue(to)*amount));
    }

    static int ink(int fill) {
        return Color.luminance(fill) >= 0.20 ? 0xff102326 : WHITE;
    }

    static int outline(int foreground, int background) {
        int diff = Math.abs(Color.red(foreground)-Color.red(background))
                + Math.abs(Color.green(foreground)-Color.green(background))
                + Math.abs(Color.blue(foreground)-Color.blue(background));
        return diff > 54 ? 0 : (ink(foreground) & 0xffffff) | 0x60000000;
    }

    GradientDrawable rounded(int fill, int radius, int line) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(fill);
        d.setCornerRadius(dp(radius));
        if (line != 0) d.setStroke(Math.max(1, dp(1)), line);
        return d;
    }

    void surface(View view, int fill, int radius, int line) {
        view.setBackground(new RippleDrawable(ColorStateList.valueOf(0x2021756f),
                rounded(fill, radius, line), rounded(WHITE, radius, 0)));
    }

    TextView label(String text, float size, int color, boolean bold) {
        TextView t = new TextView(owner);
        t.setText(text);
        t.setTextSize(size);
        t.setTextColor(color);
        t.setGravity(Gravity.CENTER_VERTICAL | Gravity.START);
        t.setIncludeFontPadding(false);
        if (bold) t.getPaint().setFakeBoldText(true);
        return t;
    }

    TextView pill(String text, float size, int color, int fill, int height, int pad, boolean bold) {
        TextView t = label(text, size, color, bold);
        t.setMaxLines(1);
        t.setEllipsize(TextUtils.TruncateAt.END);
        t.setGravity(Gravity.CENTER);
        t.setMinHeight(dp(height));
        t.setPadding(dp(pad), dp(2), dp(pad), dp(2));
        surface(t, fill, 8, 0);
        return t;
    }

    LinearLayout line() {
        LinearLayout l = new LinearLayout(owner);
        l.setGravity(Gravity.CENTER_VERTICAL);
        l.setOrientation(HORIZONTAL);
        return l;
    }

    LinearLayout stack() {
        LinearLayout l = new LinearLayout(owner);
        l.setOrientation(VERTICAL);
        return l;
    }

    void dot(TextView text, int fill) {
        GradientDrawable mark = rounded(fill, 4, 0x40093439);
        mark.setBounds(0, 0, dp(8), dp(8));
        text.setCompoundDrawables(mark, null, null, null);
        text.setCompoundDrawablePadding(dp(4));
    }

    LayoutParams margins(int width, int height, float weight, int left, int top, int right, int bottom) {
        LayoutParams params = new LayoutParams(width, height, weight);
        params.setMargins(dp(left), dp(top), dp(right), dp(bottom));
        return params;
    }

    LayoutParams flex() { return new LayoutParams(0, WRAP, 1); }

    /** Natural-width wrapping for filter and category chips. Keeps every count visible. */
    static final class Wrap extends ViewGroup {
        private final int gap;

        Wrap(Context context, int gap) { super(context); this.gap = gap; }

        @Override protected void onMeasure(int w, int h) {
            int available = Math.max(0, MeasureSpec.getSize(w) - getPaddingLeft() - getPaddingRight());
            int x = 0, y = getPaddingTop(), row = 0;
            for (int i=0; i<getChildCount(); i++) {
                View child = getChildAt(i);
                child.measure(MeasureSpec.makeMeasureSpec(available, MeasureSpec.AT_MOST),
                        MeasureSpec.makeMeasureSpec(0, MeasureSpec.UNSPECIFIED));
                int width = child.getMeasuredWidth();
                if (x > 0 && x + width > available) {
                    x = 0; y += row + gap; row = 0;
                }
                row = Math.max(row, child.getMeasuredHeight());
                x += width + gap;
            }
            setMeasuredDimension(MeasureSpec.getSize(w), resolveSize(y + row + getPaddingBottom(), h));
        }

        @Override protected void onLayout(boolean changed, int l, int t, int r, int b) {
            int x = getPaddingLeft(), y = getPaddingTop(), row = 0;
            for (int i=0; i<getChildCount(); i++) {
                View child = getChildAt(i);
                int width = child.getMeasuredWidth(), height = child.getMeasuredHeight();
                if (x > getPaddingLeft() && x + width > r - l - getPaddingRight()) {
                    x = getPaddingLeft(); y += row + gap; row = 0;
                }
                child.layout(x, y, x + width, y + height);
                row = Math.max(row, height);
                x += width + gap;
            }
        }
    }

    /** Small line icons independent of the device's emoji font. */
    final class Mark extends View {
        private final Paint pen = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final String symbol;
        private final int tint;
        Mark(String symbol, int tint) {
            super(owner);
            this.symbol = symbol;
            this.tint = tint;
            pen.setStrokeCap(Paint.Cap.ROUND);
            pen.setStrokeJoin(Paint.Join.ROUND);
        }
        @Override protected void onDraw(Canvas canvas) {
            float scale = Math.min(getWidth(),getHeight()) / 32f;
            canvas.save();
            canvas.translate((getWidth()-32*scale)/2, (getHeight()-32*scale)/2);
            canvas.scale(scale,scale);
            pen.setStyle(Paint.Style.STROKE);
            pen.setColor(tint);
            pen.setStrokeWidth(1.55f);
            if ("logo".equals(symbol)) {
                pen.setStrokeWidth(1.35f);
                for (int y : new int[]{10,16,22}) {
                    canvas.drawLine(16, y, 23, y, pen);
                    if (y == 22) canvas.drawLine(10, y, 11, y, pen);
                    else tick(canvas, 8, y-0.5f, 0.56f);
                }
            } else if ("open".equals(symbol)) {
                canvas.drawLine(10,13,16,19,pen);
                canvas.drawLine(16,19,22,13,pen);
            } else if ("closed".equals(symbol)) {
                canvas.drawLine(13,10,19,16,pen);
                canvas.drawLine(19,16,13,22,pen);
            } else {
                if ("done".equals(symbol)) {
                    pen.setStyle(Paint.Style.FILL);
                    pen.setColor(0xffc4ead9);
                    canvas.drawRoundRect(7,7,25,25,5,5,pen);
                    pen.setStyle(Paint.Style.STROKE);
                    pen.setColor(0xff267358);
                    tick(canvas,11,16,1);
                }
                pen.setStrokeWidth(1.1f);
                pen.setColor("done".equals(symbol) ? 0xff78b69c : tint);
                canvas.drawRoundRect(7,7,25,25,5,5,pen);
            }
            canvas.restore();
        }
        private void tick(Canvas c, float x, float y, float factor) {
            c.drawLine(x,y,x+factor*3,y+factor*3,pen);
            c.drawLine(x+factor*3,y+factor*3,x+factor*10,y-factor*4,pen);
        }
    }
}
