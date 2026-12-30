package com.avok4do.clrvisuals;

import net.fabricmc.api.ClientModInitializer;
import net.fabricmc.fabric.api.client.event.lifecycle.v1.ClientTickEvents;
import net.fabricmc.fabric.api.client.rendering.v1.hud.HudElementRegistry;
import net.fabricmc.fabric.api.event.player.AttackEntityCallback;
import net.minecraft.client.Minecraft;
import net.minecraft.resources.Identifier;
import net.minecraft.world.InteractionResult;
import net.minecraft.world.entity.LivingEntity;
import net.minecraft.world.phys.Vec3;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;

/** CLR Visuals — cosmetic in-world player & combat HUD, client-side only. */
public final class ClrVisualsMod implements ClientModInitializer {
    private static final Logger LOG = LoggerFactory.getLogger("clr-visuals");
    private boolean attackWasDown = false;

    @Override
    public void onInitializeClient() {
        ClrVisualsHud.config().reloadIfChanged();
        HudElementRegistry.addLast(Identifier.fromNamespaceAndPath("clr-visuals", "player_visuals"), ClrVisualsHud::extract);

        AttackEntityCallback.EVENT.register((player, level, hand, entity, hit) -> {
            if (!level.isClientSide()) return InteractionResult.PASS;
            Vec3 ndc = Minecraft.getInstance().gameRenderer.projectPointToScreen(entity.getEyePosition());
            ClrVisualsHud.onAttack(ndc.x, ndc.y);
            return InteractionResult.PASS;
        });

        ClientTickEvents.END_CLIENT_TICK.register(mc -> {
            boolean down = mc.options.keyAttack.isDown();
            if (down && !attackWasDown && mc.crosshairPickEntity instanceof LivingEntity le && le.isAlive()) {
                Vec3 ndc = mc.gameRenderer.projectPointToScreen(le.getEyePosition());
                ClrVisualsHud.onAttack(ndc.x, ndc.y);
            }
            attackWasDown = down;
        });
        LOG.info("CLR Visuals initialized (cosmetic player HUD, shared config, no packet changes)");
    }
}
