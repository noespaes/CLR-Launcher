package com.avok4do.clrvisuals;

import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;

import java.io.File;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.HashMap;
import java.util.Locale;
import java.util.Map;

/** Reads the shared CLR Visuals config written by the launcher overlay. */
public final class ClrVisualsConfig {
    private static final File FILE = System.getenv("APPDATA") != null
            ? new File(System.getenv("APPDATA"), "CLRLauncher/clr-visuals.json")
            : new File(System.getProperty("user.home"), ".clr-visuals.json");

    private long lastModified = -1L;
    private final Map<String, Boolean> modules = new HashMap<>();
    private final Map<String, Double> sliders = new HashMap<>();
    private int accent = 0xFF7D5CFF;
    private int accent2 = 0xFF4CC9FF;
    private double intensity = 0.8;

    public synchronized void reloadIfChanged() {
        long m = FILE.exists() ? FILE.lastModified() : -1L;
        if (m == lastModified) return;
        lastModified = m;
        modules.clear();
        sliders.clear();
        if (!FILE.exists()) return;
        try {
            String text = Files.readString(FILE.toPath(), StandardCharsets.UTF_8);
            JsonObject root = JsonParser.parseString(text).getAsJsonObject();
            JsonObject mods = obj(root, "Modules");
            if (mods != null) {
                for (Map.Entry<String, JsonElement> e : mods.entrySet()) {
                    if (e.getValue().isJsonPrimitive() && e.getValue().getAsJsonPrimitive().isBoolean())
                        modules.put(e.getKey().toLowerCase(Locale.ROOT), e.getValue().getAsBoolean());
                }
            }
            JsonObject sld = obj(root, "Sliders");
            if (sld != null) {
                for (Map.Entry<String, JsonElement> e : sld.entrySet()) {
                    if (e.getValue().isJsonPrimitive() && e.getValue().getAsJsonPrimitive().isNumber())
                        sliders.put(e.getKey().toLowerCase(Locale.ROOT), e.getValue().getAsDouble());
                }
            }
            accent = parseColor(str(root, "AccentHex"), 0xFF7D5CFF);
            intensity = num(root, "GlobalIntensity", 0.8);
            accent2 = mix(accent, 0xFF4CC9FF, 0.45);
        } catch (Exception ignored) {
        }
    }

    public synchronized boolean on(String id) {
        return modules.getOrDefault(id.toLowerCase(Locale.ROOT), false);
    }

    public synchronized double slider(String key, double fallback) {
        return sliders.getOrDefault(key.toLowerCase(Locale.ROOT), fallback);
    }

    public synchronized int accent() { return accent; }
    public synchronized int accent2() { return accent2; }
    public synchronized double intensity() { return intensity; }

    private static JsonObject obj(JsonObject root, String key) {
        JsonElement e = root.get(key);
        if (e == null || !e.isJsonObject()) {
            for (Map.Entry<String, JsonElement> en : root.entrySet()) {
                if (en.getKey().equalsIgnoreCase(key) && en.getValue().isJsonObject())
                    return en.getValue().getAsJsonObject();
            }
            return null;
        }
        return e.getAsJsonObject();
    }

    private static String str(JsonObject root, String key) {
        JsonElement e = root.get(key);
        if (e == null || !e.isJsonPrimitive()) {
            for (Map.Entry<String, JsonElement> en : root.entrySet()) {
                if (en.getKey().equalsIgnoreCase(key) && en.getValue().isJsonPrimitive())
                    return en.getValue().getAsString();
            }
            return null;
        }
        return e.getAsString();
    }

    private static double num(JsonObject root, String key, double fallback) {
        try {
            String s = str(root, key);
            return s == null ? fallback : Double.parseDouble(s);
        } catch (Exception e) {
            return fallback;
        }
    }

    private static int parseColor(String hex, int fallback) {
        if (hex == null) return fallback;
        String s = hex.trim().replace("#", "");
        if (s.length() == 6) {
            try {
                return 0xFF000000 | Integer.parseInt(s, 16);
            } catch (Exception ignored) {
            }
        }
        return fallback;
    }

    private static int mix(int a, int b, double t) {
        int ar = (a >> 16) & 255, ag = (a >> 8) & 255, ab = a & 255;
        int br = (b >> 16) & 255, bg = (b >> 8) & 255, bb = b & 255;
        return 0xFF000000
                | ((int) (ar + (br - ar) * t) << 16)
                | ((int) (ag + (bg - ag) * t) << 8)
                | (int) (ab + (bb - ab) * t);
    }
}
