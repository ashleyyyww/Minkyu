package app.minkyu.loader;
import android.os.Bundle;
import android.graphics.Color;
import android.graphics.drawable.ColorDrawable;
public final class LoadingActivity extends com.unity3d.player.UnityPlayerActivity {
    @Override protected void onCreate(Bundle state) {
        try {
            java.io.File expansion = new java.io.File(getObbDir(), "main.637.com.prpr.musedash.obb");
            if (!expansion.isFile()) throw new java.io.IOException("Game data missing before Unity startup");
            int cookie = (Integer) android.content.res.AssetManager.class
                    .getMethod("addAssetPath", String.class).invoke(getAssets(), expansion.getPath());
            if (cookie == 0) throw new java.io.IOException("Game data mount failed");
            android.util.Log.i("MinkyuBootstrap", "MK_EARLY_DATA_MOUNTED cookie=" + cookie);
        } catch (Exception error) {
            throw new IllegalStateException("Game data is not ready", error);
        }
        super.onCreate(state);
        getWindow().setBackgroundDrawable(new ColorDrawable(Color.rgb(20,23,25)));
        getWindow().addFlags(android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        LoadingOverlay.update(this,"Starting Muse Dash",0);
    }
}
