package com.focuspet.notifications;

final class AlarmTokenTest {
    private static int checks;
    private static void check(boolean condition, String message) {
        if (!condition) throw new AssertionError(message);
        checks++;
        System.out.println("PASS NATIVE MODEL: " + message);
    }
    private static void reject(long now, long remaining) {
        try { AlarmToken.deadline(now, remaining); throw new AssertionError("bad duration accepted"); }
        catch (IllegalArgumentException expected) { checks++; }
    }
    public static void main(String[] args) {
        check(AlarmToken.deadline(1000, 300000) == 301000, "elapsed deadline");
        reject(1000, 0); reject(1000, 14_400_001); reject(-1, 1);
        AlarmToken a = new AlarmToken("s1", "g1", 301000, 2);
        check(a.matches("s1", 301010, 2), "same session within tolerance keeps alarm");
        check(!a.matches("s2", 301010, 2), "new session supersedes alarm");
        check(!a.matches("s1", 302501, 2), "changed deadline reschedules");
        check(!a.matches("s1", 301000, 1), "permission mode change reschedules");
        check(!a.accepts("g1", 300999), "cannot notify before deadline");
        check(a.accepts("g1", 301000), "current token due");
        check(!a.accepts("old", 400000), "stale token rejected");
        AlarmToken resumed = new AlarmToken("s1", "g2", 450000, 2);
        check(!resumed.accepts("g1", 450000), "pause/resume generation rejects old alarm");
        check(resumed.accepts("g2", 450100), "new generation eligible");
        System.out.println("Native model: " + checks + " checks passed.");
    }
}
