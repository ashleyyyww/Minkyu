package app.minkyu.loader;

import android.app.Activity;
import android.graphics.Canvas;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Rect;
import android.graphics.RectF;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Typeface;
import android.view.View;
import android.view.ViewGroup;

/** A small native view, usable before Unity or its managed bindings are ready. */
public final class LoadingOverlay extends View {
    private static LoadingOverlay current;
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private String status = "Checking game files";
    private int progress = 0;
    private Bitmap icon;
    private Rect iconSource = new Rect();
    private final long animationStart = android.os.SystemClock.uptimeMillis();
    private LoadingOverlay(Activity activity) {
        super(activity); setClickable(true);
        try (java.io.InputStream input = activity.getAssets().open("minkyu/icon.png")) { icon = BitmapFactory.decodeStream(input); }
        catch (java.io.IOException ignored) { }
        if (icon != null) iconSource = alphaBounds(icon);
    }

    /** Trim the transparent padding so the artwork fills the space it is drawn into. */
    private static Rect alphaBounds(Bitmap bitmap) {
        int width = bitmap.getWidth();
        int height = bitmap.getHeight();
        if (width <= 0 || height <= 0) return new Rect(0, 0, width, height);
        int minX = width, minY = height, maxX = -1, maxY = -1;
        int[] row = new int[width];
        for (int y = 0; y < height; y++) {
            bitmap.getPixels(row, 0, width, 0, y, width, 1);
            for (int x = 0; x < width; x++) {
                if (((row[x] >>> 24) & 0xFF) > 16) {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }
        if (maxX < 0 || maxY < 0) return new Rect(0, 0, width, height);
        return new Rect(minX, minY, maxX + 1, maxY + 1);
    }

    public static void update(final Activity activity, final String status, final int progress) {
        activity.runOnUiThread(new Runnable() {
            public void run() {
                if (activity.isFinishing()) return;
                if (current == null || current.getContext() != activity) {
                    hideNow();
                    current = new LoadingOverlay(activity);
                    activity.addContentView(current, new ViewGroup.LayoutParams(-1, -1));
                    current.setElevation(10000);
                }
                current.status = status;
                current.progress = Math.max(0, Math.min(100, progress));
                current.invalidate();
            }
        });
    }
    public static void hide(final Activity activity) {
        activity.runOnUiThread(new Runnable() { public void run() { hideNow(); } });
    }
    private static void hideNow() {
        if (current != null) {
            if (current.getParent() instanceof ViewGroup) ((ViewGroup)current.getParent()).removeView(current);
            current = null;
        }
    }
    @Override protected void onDraw(Canvas canvas) {
        canvas.drawColor(Color.rgb(20, 23, 25));
        float scale = Math.min(getWidth()/1908f, getHeight()/1080f);
        float cx = getWidth()/2f;
        float titleY = getHeight()/2f + 43*scale;
        float aspect = iconSource.height() / (float) iconSource.width();
        paint.setAlpha(255);
        if (icon != null) {
            float topIconWidth = 210*scale;
            float topIconHeight = topIconWidth*aspect;
            float topIconBottom = titleY - 30*scale;
            canvas.drawBitmap(icon, iconSource, new RectF(cx-topIconWidth/2f, topIconBottom-topIconHeight, cx+topIconWidth/2f, topIconBottom), paint);
        }
        paint.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        paint.setTextSize(24*scale);
        String[] title = {"Melon", "Loader", " v0.6.5.1"};
        int[] colors = {Color.rgb(120,255,100), Color.rgb(255,51,117), Color.WHITE};
        float width = 0;
        for (String part : title) width += paint.measureText(part);
        float x = cx-width/2;
        for (int i=0;i<title.length;i++) { paint.setColor(colors[i]); canvas.drawText(title[i],x,titleY,paint); x+=paint.measureText(title[i]); }
        float left = cx-270*scale, top=titleY+16*scale, right=cx+270*scale, bottom=top+36*scale;
        paint.setColor(colors[0]); canvas.drawRect(left,top,right,bottom,paint);
        paint.setColor(Color.rgb(20,23,25)); canvas.drawRect(left+6*scale,top+6*scale,right-6*scale,bottom-6*scale,paint);
        paint.setColor(colors[1]); canvas.drawRect(left+9*scale,top+9*scale,left+9*scale+(right-left-18*scale)*progress/100f,bottom-9*scale,paint);
        paint.setColor(Color.WHITE); paint.setTextSize(16*scale);
        canvas.save(); canvas.clipRect(left+8*scale,top,right-8*scale,bottom);
        canvas.drawText(status,cx-paint.measureText(status)/2,top+24*scale,paint); canvas.restore();
        if (icon != null) {
            float phase = ((android.os.SystemClock.uptimeMillis()-animationStart)%1000L)/1000f;
            float bounce = (float)Math.sin(Math.PI*phase);
            float stretch = 1f + 0.22f*(float)Math.sin(2*Math.PI*phase);
            float cornerWidth = 66*scale;
            float cornerHeight = cornerWidth*aspect;
            float smallX = getWidth()-80*scale;
            float ground = getHeight()-35*scale;
            paint.setColor(Color.argb((int)(110-45*bounce),0,0,0));
            float shadow = cornerWidth*0.28f - 5*bounce*scale;
            canvas.drawOval(new RectF(smallX-shadow,ground+3*scale,smallX+shadow,ground+7*scale),paint);
            paint.setAlpha(255);
            canvas.save(); canvas.translate(smallX,ground-cornerHeight/2f-22*bounce*scale);
            canvas.scale(1f/stretch,stretch);
            canvas.drawBitmap(icon,iconSource,new RectF(-cornerWidth/2f,-cornerHeight/2f,cornerWidth/2f,cornerHeight/2f),paint);
            canvas.restore();
        }
        if (isAttachedToWindow()) postInvalidateDelayed(33);
    }
}
