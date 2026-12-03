using System.Collections.Generic;

/// <summary>
/// Chinese text pack. Optional and deliberately partial for P0: it exists to prove that language
/// switching and the English fallback work. Any key missing here falls back to English, which is
/// the intended behaviour, not an error.
///
/// Fill the rest only when the UI is being translated; until then a half-filled pack would just
/// mix two languages on screen.
/// </summary>
public static class ZhText
{
    public static readonly Dictionary<string, string> Pack = new Dictionary<string, string>
    {
        { "why.sameColor",
          "{card} 能出：和桌顶的 {top} 同色（{colour}）" },
        { "why.activeColourMatch", "{card} 能出：与生效颜色（{colour}）相同。" },
        { "why.activeColourMismatch", "{card} 不能出：生效颜色为 {colour}。" },
        { "tutor.playableOne", "可出牌：1 张（绿色描边）" },
        { "tutor.playableMany", "可出牌：{n} 张（绿色描边）" },
        { "tutor.activeColourLabel", "生效：{colour}" },
        { "tutor.callUno", "喊 UNO！" },
        { "scan.rescan", "重扫" },
        { "scan.waitingHand", "等待手部…" },
        { "scan.startDiscard", "先扫描桌顶牌。" },
        { "scan.showDiscard", "请将桌顶牌放到摄像头视野内。" },
        { "scan.autoHand", "自动 {seconds}s · 停留 0.5s" },
        { "scan.holding", "正在停留… {seconds}s" },
        { "scan.liveSearching", "Live：等待五次一致识别…" },
        { "scan.liveRecognising", "Live：手牌已保留，持续识别中…" },
        { "scan.liveVerifying", "Live：正在复核，保留已确认手牌" },
        { "scan.liveOccluded", "Live：多张牌被遮挡，保留原手牌" },
        { "scan.livePlayPending", "Live：再次核验缺少的可出牌" },
        { "scan.liveNeedTop", "Live：请先扫描并确认桌顶牌" },
        { "scan.liveDrawBlocked", "Live：仍有可出牌，正在复核新增牌" },
        { "scan.liveDrawChecking", "Live：正在多轮核验摸牌，暂不添加" },
        { "scan.liveDuplicateCorner", "Live：疑似同牌双角标，请展开新牌以核验" },
        { "scan.liveNeedZone", "Live：请展示持牌手，恢复绿色识别区域" },
        { "scan.liveUpdateServer", "请重启电脑识别服务，启用 Live 桌顶识别" },
        { "scan.liveTableSearching", "紫框：正在绿框外寻找桌顶牌" },
        { "scan.liveTableAmbiguous", "框外有多张牌，请保持桌顶清晰可见" },
        { "scan.liveTableChecking", "紫框桌顶：正在核验 {n}/5" },
        { "scan.liveTableConfirmed", "紫框桌顶：已多帧确认" },
        { "why.livePenalty", "{card} 不能抵消尚未结算的罚牌" },
        { "why.liveStack", "{card} 可按桌规叠加同类罚牌" },
        { "tutor.livePenaltyDraw", "轮到你且未结算时：摸 {n} 张" },
        { "scan.confirmWildDiscard", "请扫描弃牌并确认万能牌颜色" },
        { "scan.locked", "已锁定 · 长按 0.5s" },
        { "scan.handScanning", "正在扫描手牌…" },
        { "why.sameValue",
          "{card} 能出：和桌顶的 {top} 同为 {value}" },
        { "why.noMatch",
          "{card} 不能出：桌顶是 {top}，颜色和数字都不匹配" }
    };
}
