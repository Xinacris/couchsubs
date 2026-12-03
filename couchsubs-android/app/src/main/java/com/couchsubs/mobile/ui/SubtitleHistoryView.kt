// SPDX-License-Identifier: AGPL-3.0-only
package com.couchsubs.mobile.ui

import androidx.compose.animation.core.EaseOut
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.IntOffset
import com.couchsubs.mobile.core.SubtitleStack
import com.couchsubs.mobile.core.SubtitleWrap

/**
 * "Geçmiş" (Ayarlar › Altyazı › Önceki Satırlar) telefon ekranında: satırlar sohbet gibi alt alta, en yenisi en altta tam
 * boy ve tam opak; eskiler üstte %80 boyda ve [SubtitleStack.Line.dim] kadar opak (Mac, iPhone, Windows ve TV ile aynı).
 *
 * Satırlar kimlikle anahtarlıdır: yeni satır gelince eskiler yumuşakça (280 ms, yavaşlayarak) yukarı kayar, en yeni satır
 * küçülerek geçmişe geçer, en üstten düşen satır solarak çıkar, yeni satır altta solarak belirir. Geçmiş süre dolunca
 * ([SubtitleStack.Line.fading]) bütün blok 1 sn'de solar. Geçiş animasyonları kapalıysa (ya da sistemde hareket
 * azaltılmışsa) kayma yok, yalnız kısa solma. Konuşan adı renkleri öteki satırlardaki gibi ([PhoneSubtitleActivity.speakerText]).
 * Telefon, harita ve ek alan çevirileri bundan etkilenmez; onlar kendi yerlerinde çizilir.
 */
@Composable
internal fun SubtitleHistoryView(
    lines: List<SubtitleStack.Line>,
    style: TextStyle,
    scale: Float,
    color: Color,
    speakerColors: Boolean,
    wholeLine: Boolean,
    modifier: Modifier = Modifier,
) {
    val gate = motionGate()
    val moveMs = if (gate.reduced) Tokens.Motion.reduced else HISTORY_MOVE_MS
    val fading = lines.lastOrNull()?.fading == true
    val blockAlpha by animateFloatAsState(if (fading) 0f else 1f,
        tween(if (fading) HISTORY_FADE_OUT_MS else Tokens.Motion.reduced), label = "history-fade")
    LazyColumn(
        modifier.graphicsLayer { alpha = blockAlpha },
        // En yeni satır en altta: liste ters dizilir (ilk öğe en altta), sığmazsa en eski satırlar üstte kesilir.
        reverseLayout = true,
        verticalArrangement = Arrangement.spacedBy(Tokens.Space.gap, Alignment.CenterVertically),
        horizontalAlignment = Alignment.CenterHorizontally,
        userScrollEnabled = false,
    ) {
        items(lines.asReversed(), key = { it.id }) { line ->
            val current = line.role == SubtitleStack.Line.Role.CURRENT
            // Satır geçmişe geçerken %100 → %80 boya ve opaklığına yumuşakça iner.
            val size by animateFloatAsState(if (current) 1f else HISTORY_SCALE, tween(moveMs, easing = EaseOut), label = "history-size")
            val dim by animateFloatAsState(line.dim.toFloat(), tween(moveMs, easing = EaseOut), label = "history-dim")
            val wrapped = SubtitleWrap.fit(line.text)
            val factor = scale * size * wrapped.scale
            Text(PhoneSubtitleActivity.speakerText(wrapped.text, line.text, speakerColors, wholeLine),
                style = style.copy(fontSize = style.fontSize * factor, lineHeight = style.lineHeight * factor),
                color = color, textAlign = TextAlign.Center,
                modifier = Modifier.fillMaxWidth()
                    .animateItem(
                        fadeInSpec = tween(moveMs, easing = EaseOut),
                        placementSpec = if (gate.reduced) null else tween<IntOffset>(moveMs, easing = EaseOut),
                        fadeOutSpec = tween(moveMs, easing = EaseOut),
                    )
                    .graphicsLayer { alpha = dim })
        }
    }
}

/** Satırların kayma, belirme ve düşme süresi (Mac, iPhone, Windows ve TV ile aynı). */
private const val HISTORY_MOVE_MS = 280
/** Süre dolunca bütün geçmişin solma süresi ([SubtitleStack.HISTORY_FADE_OUT]). */
private const val HISTORY_FADE_OUT_MS = 1000
/** Geçmiş satırlarının yazı boyu (önceki satırlar gibi %80). */
private const val HISTORY_SCALE = 0.8f
