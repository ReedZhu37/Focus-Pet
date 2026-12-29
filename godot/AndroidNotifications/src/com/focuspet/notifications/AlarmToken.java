package com.focuspet.notifications;

/** Notification-delivery metadata only; the C# profile remains the sole session/reward authority. */
final class AlarmToken {
    static final long MAX_REMAINING_MS = 240L * 60_000L;
    static final long DEADLINE_TOLERANCE_MS = 1500L;
    final String session;
    final String generation;
    final long due;
    final int mode;

    AlarmToken(String session, String generation, long due, int mode) {
        this.session = session;
        this.generation = generation;
        this.due = due;
        this.mode = mode;
    }

    static long deadline(long now, long remaining) {
        if (now < 0 || remaining <= 0 || remaining > MAX_REMAINING_MS)
            throw new IllegalArgumentException("Invalid reminder duration");
        return Math.addExact(now, remaining);
    }

    boolean matches(String currentSession, long currentDue, int currentMode) {
        return session.equals(currentSession) && mode == currentMode &&
            Math.abs(due - currentDue) <= DEADLINE_TOLERANCE_MS;
    }

    boolean accepts(String deliveredGeneration, long now) {
        return generation.equals(deliveredGeneration) && now >= due;
    }
}
