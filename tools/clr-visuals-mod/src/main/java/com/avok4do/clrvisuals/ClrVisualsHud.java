package com.avok4do.clrvisuals;

import net.minecraft.client.DeltaTracker;
import net.minecraft.client.Minecraft;
import net.minecraft.client.gui.Font;
import net.minecraft.client.gui.GuiGraphicsExtractor;
import net.minecraft.client.player.AbstractClientPlayer;
import net.minecraft.world.entity.Entity;
import net.minecraft.world.entity.EquipmentSlot;
import net.minecraft.world.entity.LivingEntity;
import net.minecraft.world.entity.player.Player;
import net.minecraft.world.item.ItemStack;
import net.minecraft.world.phys.Vec3;

import java.util.ArrayList;
import java.util.List;

/**
 * Purely cosmetic client-side HUD for player-target visuals.
 * Reads Minecraft's own client-side entity state and renders on the HUD.
 * No packets are read, modified, intercepted or sent.
 */
public final class ClrVisualsHud {
    private static final ClrVisualsConfig CFG = new ClrVisualsConfig();
    private static final List<FloatingHit> HITS = new ArrayList<>();
    private static long hitFlashUntil = 0L;
    private static long lastReload = 0L;
    private static double lastTargetHealth = -1;
    private static int lastTargetId = -1;

    private static final class FloatingHit {
        final double nx, ny;
        final String text;
        final long born;
        FloatingHit(double nx, double ny, String text) {
            this.nx = nx; this.ny = ny; this.text = text; this.born = System.nanoTime();
        }
    }

    public static ClrVisualsConfig config() { return CFG; }

    public static void onAttack(double nx, double ny) {
        hitFlashUntil = System.nanoTime() + 230_000_000L;
        if (CFG.on("hit_particles")) {
            HITS.add(new FloatingHit(nx, ny, "HIT"));
            if (HITS.size() > 16) HITS.remove(0);
        }
    }

    public static void extract(GuiGraphicsExtractor gui, DeltaTracker delta) {
        long now = System.nanoTime();
        if (now - lastReload > 750_000_000L) {
            CFG.reloadIfChanged();
            lastReload = now;
        }
        Minecraft mc = Minecraft.getInstance();
        if (mc.level == null || mc.player == null) return;

        int w = gui.guiWidth();
        int h = gui.guiHeight();
        int accent = CFG.accent();
        int accent2 = CFG.accent2();
        Font font = mc.font;
        Player self = mc.player;

        // Track health delta on the crosshair target so hit numbers reflect real client-side HP changes.
        Entity target = mc.crosshairPickEntity;
        if (target instanceof LivingEntity living && living.isAlive() && living != self) {
            if (lastTargetId != living.getId()) {
                lastTargetId = living.getId();
                lastTargetHealth = living.getHealth();
            } else if (living.getHealth() < lastTargetHealth && CFG.on("hit_particles")) {
                int dmg = (int) Math.ceil(lastTargetHealth - living.getHealth());
                Vec3 p = mc.gameRenderer.projectPointToScreen(living.getEyePosition());
                HITS.add(new FloatingHit(p.x, p.y, "-" + dmg));
                if (HITS.size() > 16) HITS.remove(0);
            }
            lastTargetHealth = living.getHealth();
        } else {
            lastTargetId = -1;
            lastTargetHealth = -1;
        }

        if (CFG.on("name_tags")) drawNameTags(gui, mc, font, w, h, accent, accent2);
        if (CFG.on("target_circle") && target instanceof LivingEntity le && le != self)
            drawTargetCircle(gui, mc, le, w, h, accent);
        if (CFG.on("target_hud") && target instanceof LivingEntity le2 && le2 != self)
            drawTargetHud(gui, mc, font, le2, w, h, accent, accent2);
        if (CFG.on("armor_hud")) drawArmorHud(gui, font, self, w, h, accent);
        if (CFG.on("health_hud")) drawHealthHud(gui, font, self, w, h, accent, accent2);
        if (CFG.on("attack_indicator")) drawAttackIndicator(gui, self, w, h, accent, accent2);
        if (CFG.on("hit_marker") && now < hitFlashUntil) drawHitMarker(gui, w, h, accent2, now);
        if (CFG.on("hit_particles")) drawFloatingHits(gui, font, w, h, accent2, now);
    }

    private static ScreenPoint project(Minecraft mc, Vec3 point, int w, int h) {
        Vec3 ndc = mc.gameRenderer.projectPointToScreen(point);
        if (ndc.z < -1.0 || ndc.z > 1.0) return null;
        int sx = (int) ((ndc.x * 0.5 + 0.5) * w);
        int sy = (int) ((1.0 - (ndc.y * 0.5 + 0.5)) * h);
        if (sx < -200 || sx > w + 200 || sy < -100 || sy > h + 100) return null;
        return new ScreenPoint(sx, sy);
    }

    private record ScreenPoint(int x, int y) {}

    private static void drawNameTags(GuiGraphicsExtractor gui, Minecraft mc, Font font,
                                     int w, int h, int accent, int accent2) {
        Player self = mc.player;
        for (AbstractClientPlayer p : mc.level.players()) {
            if (p == self || !p.isAlive()) continue;
            double dist = self.distanceTo(p);
            if (dist > 40) continue;
            ScreenPoint sp = project(mc, p.getEyePosition().add(0, 0.75, 0), w, h);
            if (sp == null) continue;
            String name = p.getDisplayName().getString();
            int tw = font.width(name);
            int bw = Math.max(76, tw + 14);
            int x = sp.x - bw / 2;
            int y = sp.y - 36;
            gui.fill(x, y, x + bw, y + 30, 0xD80F1426);
            gui.outline(x, y, x + bw, y + 30, accent);
            gui.fill(x, y, x + bw, y + 2, accent2);
            gui.centeredText(font, name, sp.x, y + 4, 0xFFFFFFFF);
            float hp = Math.max(0, p.getHealth());
            float maxHp = Math.max(1, p.getMaxHealth());
            int barW = bw - 10;
            gui.fill(x + 5, y + 19, x + 5 + barW, y + 24, 0xFF2A324A);
            int hpW = (int) (barW * (hp / maxHp));
            int hpColor = hp / maxHp > 0.5 ? 0xFF47E8A0 : (hp / maxHp > 0.25 ? 0xFFFFC857 : 0xFFFF5B6E);
            gui.fill(x + 5, y + 19, x + 5 + hpW, y + 24, hpColor);
            gui.text(font, "HP " + (int) Math.ceil(hp) + "  ARMOR " + p.getArmorValue(), x + 5, y + 25, 0xFFB9C6E8);
        }
    }

    private static void drawTargetCircle(GuiGraphicsExtractor gui, Minecraft mc, LivingEntity target,
                                         int w, int h, int accent) {
        ScreenPoint sp = project(mc, target.getBoundingBox().getCenter(), w, h);
        if (sp == null) return;
        int r = 26;
        for (int i = 0; i < 24; i++) {
            double a0 = i * Math.PI / 12.0;
            double a1 = (i + 0.65) * Math.PI / 12.0;
            int x0 = sp.x + (int) (Math.cos(a0) * r);
            int y0 = sp.y + (int) (Math.sin(a0) * r);
            int x1 = sp.x + (int) (Math.cos(a1) * r);
            int y1 = sp.y + (int) (Math.sin(a1) * r);
            gui.fill(Math.min(x0, x1), Math.min(y0, y1), Math.max(x0, x1) + 2, Math.max(y0, y1) + 2, accent);
        }
    }

    private static void drawTargetHud(GuiGraphicsExtractor gui, Minecraft mc, Font font, LivingEntity target,
                                      int w, int h, int accent, int accent2) {
        double scale = Clamp(CFG.slider("target_scale", 1.0), 0.7, 1.5);
        int x = (int) (w / 2 + 64);
        int y = (int) (h / 2 - 58);
        int pw = (int) (178 * scale);
        int ph = (int) (76 * scale);
        x = Math.min(x, w - pw - 12);
        y = Math.max(12, Math.min(y, h - ph - 64));

        gui.pose().pushMatrix();
        gui.pose().translate(x, y);
        gui.pose().scale((float) scale, (float) scale);
        gui.fill(0, 0, 178, 76, 0xE612182B);
        gui.outline(0, 0, 178, 76, accent);
        gui.fill(0, 0, 178, 3, accent2);

        String name = target.getDisplayName().getString();
        if (font.width(name) > 162) name = name.substring(0, Math.min(name.length(), 18)) + "...";
        gui.text(font, name, 8, 8, 0xFFFFFFFF);
        float dist = mc.player.distanceTo(target);
        gui.text(font, String.format(java.util.Locale.ROOT, "%.1f m", dist), 132, 8, 0xFF9CB0D8);

        float hp = Math.max(0, target.getHealth());
        float maxHp = Math.max(1, target.getMaxHealth());
        gui.text(font, "HP " + (int) Math.ceil(hp) + "/" + (int) Math.ceil(maxHp), 8, 24, 0xFFDCE6FF);
        gui.fill(8, 36, 170, 43, 0xFF2A324A);
        int hpw = (int) (162 * (hp / maxHp));
        int hpColor = hp / maxHp > 0.5 ? 0xFF47E8A0 : (hp / maxHp > 0.25 ? 0xFFFFC857 : 0xFFFF5B6E);
        gui.fill(8, 36, 8 + hpw, 43, hpColor);

        int armor = target.getArmorValue();
        gui.text(font, "ARMOR " + armor + "/20", 8, 48, 0xFFB9C6E8);
        gui.fill(8, 59, 170, 63, 0xFF2A324A);
        gui.fill(8, 59, 8 + (int) (162 * (armor / 20.0)), 63, accent2);

        EquipmentSlot[] slots = { EquipmentSlot.HEAD, EquipmentSlot.CHEST, EquipmentSlot.LEGS, EquipmentSlot.FEET };
        for (int i = 0; i < slots.length; i++) {
            ItemStack stack = target.getItemBySlot(slots[i]);
            if (!stack.isEmpty()) gui.item(stack, 108 + i * 16, 45);
        }
        gui.pose().popMatrix();
    }

    private static void drawArmorHud(GuiGraphicsExtractor gui, Font font, Player self,
                                     int w, int h, int accent) {
        int x = 14;
        int y = h - 96;
        gui.fill(x - 6, y - 16, x + 88, y + 62, 0xCC111827);
        gui.outline(x - 6, y - 16, x + 88, y + 62, accent);
        gui.text(font, "ARMOR " + self.getArmorValue() + "/20", x, y - 12, 0xFFFFFFFF);
        EquipmentSlot[] slots = { EquipmentSlot.HEAD, EquipmentSlot.CHEST, EquipmentSlot.LEGS, EquipmentSlot.FEET };
        for (int i = 0; i < slots.length; i++) {
            ItemStack s = self.getItemBySlot(slots[i]);
            int sx = x + i * 22;
            gui.fill(sx, y, sx + 20, y + 20, 0xFF242C44);
            gui.outline(sx, y, sx + 20, y + 20, accent);
            if (!s.isEmpty()) {
                gui.item(s, sx + 2, y + 2);
                if (s.getMaxDamage() > 0) {
                    int pct = (int) (100 * (1 - s.getDamageValue() / (double) s.getMaxDamage()));
                    gui.text(font, pct + "%", sx + 1, y + 22, pct > 40 ? 0xFF9BE8B8 : 0xFFFF8877);
                }
            }
        }
    }

    private static void drawHealthHud(GuiGraphicsExtractor gui, Font font, Player self,
                                      int w, int h, int accent, int accent2) {
        int bw = 132;
        int x = 108;
        int y = h - 96;
        float hp = Math.max(0, self.getHealth());
        float maxHp = Math.max(1, self.getMaxHealth());
        gui.fill(x, y, x + bw, y + 34, 0xCC111827);
        gui.outline(x, y, x + bw, y + 34, accent);
        gui.text(font, "HP " + (int) Math.ceil(hp) + "/" + (int) Math.ceil(maxHp), x + 6, y + 3, 0xFFFFFFFF);
        gui.fill(x + 6, y + 18, x + bw - 6, y + 27, 0xFF2A324A);
        int hpw = (int) ((bw - 12) * (hp / maxHp));
        int hpColor = hp / maxHp > 0.5 ? 0xFF47E8A0 : (hp / maxHp > 0.25 ? 0xFFFFC857 : 0xFFFF5B6E);
        gui.fill(x + 6, y + 18, x + 6 + hpw, y + 27, hpColor);
        gui.fill(x + 6, y + 29, x + 6 + (int) ((bw - 12) * CFG.intensity()), y + 31, accent2);
    }

    private static void drawAttackIndicator(GuiGraphicsExtractor gui, Player self,
                                            int w, int h, int accent, int accent2) {
        float ready = self.getAttackStrengthScale(0.0f);
        int bw = 56;
        int x = w / 2 - bw / 2;
        int y = h / 2 + 26;
        gui.fill(x, y, x + bw, y + 4, 0x99222B44);
        gui.fill(x, y, x + (int) (bw * ready), y + 4, ready >= 0.99f ? accent2 : accent);
    }

    private static void drawHitMarker(GuiGraphicsExtractor gui, int w, int h, int color, long now) {
        int alpha = (int) (255 * Math.max(0, 1 - (now - hitFlashUntil + 230_000_000L) / 230_000_000.0));
        int c = (Math.min(255, alpha) << 24) | (color & 0xFFFFFF);
        int cx = w / 2, cy = h / 2, r = 8, g = 4;
        gui.fill(cx - r, cy - r, cx - g, cy - g, c);
        gui.fill(cx + g, cy - r, cx + r, cy - g, c);
        gui.fill(cx - r, cy + g, cx - g, cy + r, c);
        gui.fill(cx + g, cy + g, cx + r, cy + r, c);
    }

    private static void drawFloatingHits(GuiGraphicsExtractor gui, Font font, int w, int h,
                                         int color, long now) {
        HITS.removeIf(f -> now - f.born > 750_000_000L);
        for (FloatingHit f : HITS) {
            double t = (now - f.born) / 750_000_000.0;
            int sx = (int) ((f.nx * 0.5 + 0.5) * w);
            int sy = (int) ((1.0 - (f.ny * 0.5 + 0.5)) * h - t * 32);
            int a = (int) (255 * (1 - t));
            gui.centeredText(font, f.text, sx, sy, (Math.max(0, Math.min(255, a)) << 24) | (color & 0xFFFFFF));
        }
    }

    private static double Clamp(double v, double min, double max) {
        return Math.max(min, Math.min(max, v));
    }
}
