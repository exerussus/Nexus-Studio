package nexusstudio.app;

import android.content.Context;

import org.libsdl.app.SDLActivity;
import org.libsdl.app.SDLSurface;

/**
 * The engine's activity: SDL's activity with a surface that keeps the accelerometer off.
 * SDL listens to it all the time (about 50 events a second) only to report device rotation;
 * the engine follows the window size instead, and an idle app should not wake for sensors.
 */
public class NxActivity extends SDLActivity {
    @Override
    protected SDLSurface createSDLSurface(Context context) {
        return new NxSurface(context);
    }
}
