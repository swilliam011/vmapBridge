'use strict';
// Exact desktop map-layers.js ramps. Year bounds come from strict int32 pin years.
const VMapColours = {
    scoreRamp(s) { s=Math.min(Math.max(s,1),10);const ratio=(s-1)/9;return 'rgb('+Math.round(112+143*ratio)+','+Math.round(94+121*ratio)+','+Math.round(82-82*ratio)+')'; },
    pin(fields,mode,minYear,maxYear) {
        if(mode==='score'){if(!fields[8])return '#808080';const s=parseFloat(fields[8]);return Number.isNaN(s)?'#808080':this.scoreRamp(s);}
        const y=parseInt(fields[2]);if(Number.isNaN(y))return '#808080';const range=maxYear-minYear,ratio=range<=0?1:(y-minYear)/range,v=Math.round(ratio*255);return 'rgb('+v+','+v+','+v+')';
    },
    segment(i,count) {const t=count<=1?.5:i/(count-1);const r=t<.5?Math.round(510*t):255,g=t<.5?255:Math.round(510*(1-t));const hex=v=>Math.max(0,Math.min(255,v)).toString(16).padStart(2,'0');return '#'+hex(r)+hex(g)+'00';}
};
if(typeof module!=='undefined')module.exports=VMapColours;
