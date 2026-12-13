package nexusstudio.app;

import android.content.Context;
import android.hardware.Sensor;

import org.libsdl.app.SDLSurface;

/** SDL's surface without the always-on accelerometer (see {@link NxActivity}). */
public class NxSurface extends SDLSurface {
    public NxSurface(Context context) {
        super(context);
    }

    @Override
    protected void enableSensor(int sensortype, boolean enabled) {
        if (sensortype == Sensor.TYPE_ACCELEROMETER && enabled) {
            return;
        }

        super.enableSensor(sensortype, enabled);
    }
}
