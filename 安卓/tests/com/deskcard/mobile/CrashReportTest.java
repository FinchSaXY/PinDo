package com.deskcard.mobile;

public final class CrashReportTest {
    public static void main(String[] args) {
        Throwable failure = new NullPointerException("SECRET-EMAIL@example.invalid:fake-password");
        failure.setStackTrace(new StackTraceElement[]{
            new StackTraceElement("com.android.internal.policy.PhoneWindow", "getInsetsController",
                "PhoneWindow.java", 3600),
            new StackTraceElement("com.deskcard.mobile.MainActivity", "buildScreen", "MainActivity.java", 226)
        });
        String info = CrashReport.describe(new RuntimeException("private title", failure), 35, "0.4.1");
        if (!info.startsWith("PinDo v0.4.1") || !info.contains("35") || !info.contains("NullPointerException")
                || !info.contains("MainActivity.buildScreen") || !info.contains("226")
                || info.contains("example.invalid") || info.contains("fake-password") || info.contains("private title")) {
            throw new AssertionError("Crash diagnostics missing location or contain exception text");
        }
        System.out.println("PASS local crash report location and redaction");
    }
}
