package com.deskcard.mobile;

/** Store code locations only. Throwable messages can contain task text or credentials. */
final class CrashReport {
    private CrashReport() { }

    static String describe(Throwable error, int api, String version) {
        StringBuilder report = new StringBuilder("PinDo v").append(version)
                .append(" · Android API ").append(api);
        for (int depth = 0; depth < 5 && error != null; depth++, error = error.getCause()) {
            report.append('\n').append(error.getClass().getName());
            int count = 0;
            for (StackTraceElement frame : error.getStackTrace()) {
                String type = frame.getClassName();
                if (!type.startsWith("com.deskcard.mobile.") && !type.startsWith("android.")
                        && !type.startsWith("com.android.internal.")) continue;
                if (count >= 2 && !type.startsWith("com.deskcard.mobile.")) continue;
                report.append("\n  ").append(type.substring(type.lastIndexOf('.') + 1))
                        .append('.').append(frame.getMethodName()).append(" (").append(frame.getLineNumber()).append(')');
                if (++count >= 7) break;
            }
        }
        return report.toString();
    }
}
