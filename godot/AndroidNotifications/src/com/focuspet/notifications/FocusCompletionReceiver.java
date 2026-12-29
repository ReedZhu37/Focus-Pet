package com.focuspet.notifications;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

/** Private explicit alarm receiver; never starts a service or mutates the C# profile. */
public final class FocusCompletionReceiver extends BroadcastReceiver {
    @Override public void onReceive(Context context, Intent intent) {
        FocusNotificationBridge.deliver(context, intent);
    }
}
