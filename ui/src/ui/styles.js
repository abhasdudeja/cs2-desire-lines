// The panel's stylesheet, injected once as a <style> element (the module exports hasCSS = false, like BetterTransitView). Everything is sized in rem: the game
// scales its root font size with the screen (1 rem = 1 px at 1080p, 2 at 4K), so one set of numbers serves both. Flexbox only (no grid, no gap, no native select).
export const CSS = `
.od-root{font-size:13rem;line-height:1.3;color:#e8edf7;font-family:inherit;pointer-events:auto}
.od-root *{box-sizing:border-box}
.od-panel{width:1180rem;max-width:96vw}
.od-body{display:flex;flex-direction:row;height:700rem;max-height:82vh;background:rgba(24,32,50,0.94);border-top:1rem solid rgba(255,255,255,.08)}
.od-side{width:292rem;flex:0 0 292rem;min-height:0;border-right:1rem solid rgba(255,255,255,.08);background:rgba(15,21,36,.55)}
.od-side-in{padding:8rem 10rem 12rem 10rem}
.od-scroll{overflow-y:auto;overflow-x:hidden}
.od-main{flex:1 1 0;min-width:0;min-height:0;display:flex;flex-direction:column}
.od-tabs{display:flex;flex-direction:row;align-items:center;padding:6rem 10rem 0 10rem;border-bottom:1rem solid rgba(255,255,255,.1)}
.od-tab{padding:8rem 14rem;margin-right:4rem;border-radius:6rem 6rem 0 0;color:#aeb9cf;cursor:pointer;font-size:14rem;border-bottom:3rem solid transparent}
.od-tab:hover{color:#fff;background:rgba(255,255,255,.06)}
.od-tab.on{color:#fff;border-bottom-color:#5aa9ff;background:rgba(90,169,255,.12)}
.od-spacer{flex:1 1 auto}
/* drawn symbols (the game's font lacks the arrow, check and symbol glyphs: they must be shapes, see docs/COHTML_NOTES.md). A chevron is a square with two borders, turned */
.od-chev{display:block;width:6rem;height:6rem;flex:0 0 6rem;border-right:2rem solid #9fb0cc;border-bottom:2rem solid #9fb0cc}
.od-chev.down{transform:rotate(45deg)}
.od-chev.up{transform:rotate(-135deg)}
.od-chev.right{transform:rotate(-45deg)}
.od-chev.left{transform:rotate(135deg)}
.od-step{display:flex;align-items:center;justify-content:center;width:10rem;height:14rem}
.od-gc.sorted .od-chev{border-color:#fff}
.od-tick{display:block;width:4rem;height:8rem;flex:0 0 8rem;margin-top:-2rem;border-right:2rem solid #fff;border-bottom:2rem solid #fff;transform:rotate(45deg)}
.od-swap{display:flex;flex-direction:column;align-items:center;justify-content:center;width:10rem;height:14rem;margin-right:8rem;flex:0 0 10rem}
.od-swap>.od-chev{border-color:#e8edf7;width:5rem;height:5rem;flex:0 0 5rem}
.od-swap>.od-chev.up{margin-bottom:-1rem;margin-top:3rem}
.od-swap>.od-chev.down{margin-top:2rem;margin-bottom:2rem}
.od-cross{position:relative;display:block;width:12rem;height:12rem;flex:0 0 12rem}
.od-cross>i{display:block;position:absolute;left:-1rem;top:5rem;width:14rem;height:2rem;background:#e8edf7}
.od-cross>i.a{transform:rotate(45deg)}
.od-cross>i.b{transform:rotate(-45deg)}
.od-sep{display:block;width:1rem;height:12rem;flex:0 0 1rem;margin:0 9rem;background:rgba(255,255,255,.3)}
/* text with elements inside (tRich): a flex row, every text piece is its own item whose leading / trailing space is a margin (cohtml drops the space at an element boundary) */
.od-rich{display:flex;flex-direction:row;flex-wrap:wrap;align-items:flex-start;min-width:0}
.od-rt{display:block}
.od-summary{padding:6rem 12rem;color:#aeb9cf;font-size:12rem;min-height:30rem;display:flex;flex-direction:row;align-items:center;flex-wrap:wrap}
.od-sumpart{flex:0 1 auto}
.od-summary b{color:#fff;font-weight:600}
.od-content{flex:1 1 0;min-height:0;position:relative}
.od-content-in{padding:4rem 12rem 10rem 12rem}
.od-foot{display:flex;flex-direction:row;align-items:center;padding:7rem 12rem;border-top:1rem solid rgba(255,255,255,.1);background:rgba(15,21,36,.55);min-height:44rem;flex-wrap:wrap}
.od-sec{margin-top:11rem}
.od-sec>.od-sec-t{font-size:11rem;letter-spacing:.6rem;text-transform:uppercase;color:#8d9bb8;margin-bottom:5rem;display:flex;flex-direction:row;align-items:center}
.od-chips{display:flex;flex-direction:row;flex-wrap:wrap}
.od-chip{display:flex;flex-direction:row;align-items:center;padding:3rem 8rem;margin:0 4rem 4rem 0;border-radius:11rem;background:rgba(255,255,255,.08);border:1rem solid rgba(255,255,255,.12);color:#cfd8ea;cursor:pointer;font-size:12rem}
.od-chip:hover{background:rgba(255,255,255,.16)}
.od-chip.on{background:rgba(90,169,255,.28);border-color:#5aa9ff;color:#fff}
.od-dot{width:9rem;height:9rem;border-radius:5rem;margin-right:5rem;flex:0 0 9rem}
.od-btn{display:flex;flex-direction:row;align-items:center;justify-content:center;padding:5rem 12rem;margin-right:6rem;border-radius:5rem;background:rgba(255,255,255,.1);border:1rem solid rgba(255,255,255,.18);color:#e8edf7;cursor:pointer;font-size:12.5rem;white-space:nowrap}
.od-btn:hover{background:rgba(255,255,255,.2)}
.od-btn.pri{background:#3a78d6;border-color:#5aa9ff;color:#fff}
.od-btn.pri:hover{background:#4a88e6}
.od-btn.off{opacity:.45;cursor:default}
.od-btn.sm{padding:3rem 8rem;font-size:11.5rem}
.od-dd{position:relative;display:block;margin-right:6rem;margin-bottom:4rem;max-width:100%}
.od-dd-b{display:flex;flex-direction:row;align-items:center;justify-content:space-between;min-width:120rem;padding:5rem 9rem;border-radius:5rem;background:rgba(255,255,255,.09);border:1rem solid rgba(255,255,255,.18);color:#e8edf7;cursor:pointer;font-size:12.5rem}
.od-dd-b:hover{background:rgba(255,255,255,.17)}
.od-dd-b>.od-chev{margin-left:8rem;margin-top:-3rem}
.od-dd-ov{position:fixed;left:0;top:0;right:0;bottom:0;z-index:40}
.od-dd-l{position:absolute;left:0;top:100%;margin-top:2rem;min-width:100%;max-height:260rem;z-index:41;background:#1b2740;border:1rem solid rgba(255,255,255,.28);border-radius:5rem;box-shadow:0 6rem 20rem rgba(0,0,0,.6)}
.od-dd-l.up{top:auto;bottom:100%;margin-top:0;margin-bottom:2rem}
.od-dd-i{display:flex;flex-direction:row;align-items:center;padding:5rem 10rem;cursor:pointer;color:#dfe6f4;white-space:nowrap;font-size:12.5rem}
.od-dd-i:hover{background:rgba(90,169,255,.25)}
.od-dd-i.on{color:#fff;background:rgba(90,169,255,.18)}
.od-ck{width:13rem;height:13rem;border-radius:3rem;border:1rem solid rgba(255,255,255,.5);margin-right:7rem;flex:0 0 13rem;display:flex;align-items:center;justify-content:center}
.od-ck.on{background:#3a78d6;border-color:#5aa9ff}
.od-seg{display:flex;flex-direction:row;border:1rem solid rgba(255,255,255,.2);border-radius:5rem;overflow:hidden;margin-right:6rem;margin-bottom:4rem}
.od-seg>div{padding:4rem 10rem;cursor:pointer;color:#bac5db;font-size:12rem;background:rgba(255,255,255,.05);border-right:1rem solid rgba(255,255,255,.12)}
.od-seg>div:last-child{border-right:none}
.od-seg>div.on{background:#3a78d6;color:#fff}
.od-seg>div:hover{background:rgba(255,255,255,.15)}
.od-seg>div.on:hover{background:#4a88e6}
.od-row{display:flex;flex-direction:row;align-items:center;flex-wrap:wrap}
.od-lbl{color:#8d9bb8;font-size:11.5rem;margin-right:6rem}
.od-strip{display:flex;flex-direction:row;margin-bottom:5rem}
.od-sl{flex:1 1 0;height:26rem;margin-right:2rem;background:rgba(255,255,255,.1);border-radius:3rem;cursor:pointer;font-size:9rem;color:#9fb0cc;display:flex;align-items:flex-end;justify-content:center;padding-bottom:2rem}
.od-sl.on{background:#3a78d6;color:#fff}
.od-sl.anchor{background:#f0a23a;color:#111}
.od-sl:hover{background:rgba(90,169,255,.5)}
.od-note{color:#8d9bb8;font-size:11.5rem;margin-top:4rem}
.od-msg{margin:18rem 6rem;padding:14rem 16rem;border-radius:7rem;background:rgba(255,255,255,.06);border:1rem solid rgba(255,255,255,.14);color:#dfe6f4;font-size:13.5rem}
.od-msg.err{border-color:#ff6b5e;background:rgba(255,107,94,.12)}
.od-msg.warn{border-color:#f0a23a;background:rgba(240,162,58,.12)}
.od-msg h4{margin:0 0 6rem 0;font-size:15rem;color:#fff;font-weight:600}
.od-badge{display:block;padding:2rem 8rem;border-radius:9rem;font-size:11rem;font-weight:700;letter-spacing:.5rem;margin-left:8rem}
.od-badge.demo{background:#f0a23a;color:#1b1b1b}
.od-badge.real{background:#46b97a;color:#07210f}
.od-badge.city{background:rgba(120,170,255,.25);color:#e8f0ff;max-width:260rem;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.od-badge.rec{background:rgba(255,255,255,.14);color:#dfe6f4}
.od-badge.rec.on{background:#d9453a;color:#fff}
/* The "table": flex rows (cohtml does no table layout, see docs/COHTML_NOTES.md). A row is a flex row, a cell is a block with a fixed (flex: 0 0 Nrem) or flexible (flex: G 1 0) width set inline by ui/grid.js */
.od-gt{width:100%;font-size:12.5rem}
.od-gr{display:flex;flex-direction:row;align-items:center;border-bottom:1rem solid rgba(255,255,255,.06)}
.od-gr:hover{background:rgba(255,255,255,.06)}
.od-gr.hl{background:rgba(90,169,255,.18)}
.od-gr.head{border-bottom:1rem solid rgba(255,255,255,.2);background:rgba(24,32,50,.98)}
.od-gr.head:hover{background:rgba(24,32,50,.98)}
.od-gc{display:block;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;padding:4rem 8rem}
.od-gc.num{text-align:right}
.od-gc.fx{display:flex;flex-direction:row;align-items:center}
.od-gc.fx>*{flex:0 0 auto}
.od-gc.fx>.od-grow{flex:0 1 auto;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.od-gr.head .od-gc{padding:6rem 8rem;color:#9fb0cc;font-weight:600;font-size:11.5rem}
.od-gr.head .od-gc.sortable{cursor:pointer}
.od-gr.head .od-gc.sortable:hover{color:#fff}
.od-gr.head .od-gc.sorted{color:#fff}
.od-gsort{display:flex;flex-direction:row;align-items:center}
.od-gc.num .od-gsort{justify-content:flex-end}
.od-gsort>span{min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.od-gsort>.od-chev{margin-left:7rem}
.od-mode{display:flex;flex-direction:row;align-items:center}
.od-mode>.od-dot{margin-right:6rem}
.od-mode>.od-grow{flex:0 1 auto;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.od-gc .od-share,.od-gc .od-bar{min-width:0}
.od-ml{margin-left:8rem}
.od-link{color:#9cc8ff;cursor:pointer}
.od-link:hover{text-decoration:underline;color:#fff}
.od-bar{display:flex;flex-direction:row;height:10rem;border-radius:3rem;overflow:hidden;background:rgba(255,255,255,.08);min-width:90rem}
.od-bar>div{height:100%}
.od-share{position:relative;height:16rem;min-width:110rem;background:rgba(255,255,255,.06);border-radius:3rem}
.od-share>i{position:absolute;left:0;top:0;bottom:0;background:rgba(90,169,255,.55);border-radius:3rem;display:block}
.od-share>span{position:relative;padding-left:5rem;font-size:11.5rem;line-height:16rem}
.od-two{display:flex;flex-direction:row;align-items:flex-start}
.od-chart{flex:1 1 0;min-width:0}
.od-list{width:292rem;flex:0 0 292rem;margin-left:12rem}
.od-li{display:flex;flex-direction:row;align-items:center;padding:5rem 6rem;border-bottom:1rem solid rgba(255,255,255,.07);cursor:pointer}
.od-li:hover,.od-li.hl{background:rgba(90,169,255,.18)}
.od-li .nm{flex:1 1 auto;min-width:0;margin-right:8rem;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.od-li .v{width:54rem;text-align:right;flex:0 0 54rem;font-variant-numeric:tabular-nums}
.od-li .p{width:48rem;text-align:right;flex:0 0 48rem;color:#9fb0cc;font-size:11.5rem}
.od-li .od-bar{min-width:0}
.od-li .rk{width:18rem;flex:0 0 18rem;color:#8d9bb8;font-size:11rem}
.od-hover{min-height:36rem;margin-top:6rem;padding:6rem 10rem;border-radius:5rem;background:rgba(255,255,255,.06);font-size:12.5rem;color:#dfe6f4}
.od-svg{display:block;position:absolute;left:0;top:0}
.od-svgbox{position:relative;overflow:hidden;max-width:100%;background:rgba(10,15,28,.55);border-radius:7rem}
.od-lab{display:flex;flex-direction:row;pointer-events:none;position:absolute;font-size:11.5rem;line-height:14rem;height:14rem;white-space:nowrap;color:#e8edf7;overflow:hidden}
.od-lab>span{flex:0 0 auto;background:rgba(10,15,28,.72);padding:0 3rem;border-radius:3rem}
.od-lab.b{font-weight:700}
.od-lab.dim{font-size:9rem;color:#8d9bb8}
.od-lab.dim>span{background:transparent;padding:0}
.od-lab.start{justify-content:flex-start}
.od-lab.middle{justify-content:center}
.od-lab.end{justify-content:flex-end}
.od-path{overflow:hidden;text-overflow:ellipsis;white-space:nowrap;max-width:100%}
.od-lab.click>span{pointer-events:auto;cursor:pointer}
.od-grid{display:flex;flex-direction:row;flex-wrap:wrap;margin:4rem -3rem 0 -3rem}
.od-gc{width:200rem;flex:0 0 200rem;margin:3rem;background:rgba(10,15,28,.55);border:1rem solid rgba(255,255,255,.07);border-radius:7rem;cursor:pointer;overflow:hidden}
.od-gc:hover{border-color:rgba(90,169,255,.75)}
.od-gc .od-svgbox{background:transparent;border-radius:0}
.od-gh{display:flex;flex-direction:row;align-items:center;padding:4rem 7rem 1rem 7rem;font-size:12rem}
.od-gh .nm{flex:1 1 0;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;font-weight:700}
.od-gh .v{flex:0 0 auto;margin-left:6rem;color:#aeb9cf;font-variant-numeric:tabular-nums}
.od-gf{padding:0 7rem 4rem 7rem;font-size:10rem;color:#8d9bb8;min-height:15rem}
.od-legend{display:flex;flex-direction:row;flex-wrap:wrap;margin:4rem 0 2rem 0}
.od-legend>div{display:flex;flex-direction:row;align-items:center;margin-right:12rem;font-size:11.5rem;color:#c3cde0}
.od-kpis{display:flex;flex-direction:row;flex-wrap:wrap;margin:2rem 0 8rem 0}
.od-kpi{padding:7rem 12rem;margin:0 8rem 6rem 0;border-radius:6rem;background:rgba(255,255,255,.07);min-width:118rem}
.od-kpi .l{font-size:11rem;color:#8d9bb8;text-transform:uppercase;letter-spacing:.4rem}
.od-kpi .v{font-size:19rem;font-weight:600;color:#fff}
.od-kpi .s{font-size:11rem;color:#9fb0cc}
.od-pos{color:#6fe3a3}
.od-neg{color:#ff8c82}
.od-div{display:flex;flex-direction:row;align-items:center;height:20rem;margin-bottom:3rem}
.od-div .t{width:132rem;flex:0 0 132rem;font-size:12rem;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.od-div .h{flex:1 1 0;position:relative;height:14rem;background:rgba(255,255,255,.05);border-radius:3rem}
.od-div .h>i{position:absolute;top:0;bottom:0;border-radius:3rem;display:block}
.od-div .n{width:58rem;flex:0 0 58rem;text-align:right;font-size:12rem;font-variant-numeric:tabular-nums}
.od-cols{display:flex;flex-direction:row}
.od-cols>div{flex:1 1 0;min-width:0;margin-right:16rem}
.od-cols>div:last-child{margin-right:0}
.od-h3{font-size:13.5rem;font-weight:600;color:#fff;margin:10rem 0 6rem 0}
.od-fab{position:relative;pointer-events:auto}
.od-spin{color:#9fb0cc;font-size:12rem;margin-left:10rem}
.od-small{font-size:11.5rem;color:#9fb0cc}
.od-mono{font-family:Consolas,monospace;font-size:11.5rem;word-break:break-all;color:#b9d7ff}
`;

let injected = false;
export function injectCss() {
  if (injected || typeof document === "undefined") return;
  try {
    const el = document.createElement("style");
    el.id = "cs2od-css";
    el.textContent = CSS;
    (document.head || document.documentElement).appendChild(el);
    injected = true;
  } catch (e) {
    /* without the sheet the panel is unstyled but still works */
  }
}
