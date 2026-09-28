const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const colour=require('../app/src/main/assets/colours.js');
const desktop=fs.readFileSync('src/VMap/wwwroot/js/map-layers.js','utf8');
const scope={};
vm.runInNewContext(desktop.slice(desktop.indexOf('    function scoreRamp'),desktop.indexOf('    function areaColor'))+desktop.slice(desktop.indexOf('    function spectrumColor'),desktop.indexOf('    function redrawPathLines')),scope);
let checks=0;
for(const score of ['', 'bad','0','1','3.5','10','12','5 points','Infinity']){
 const f=Array(12).fill('');f[8]=score;
 assert.equal(colour.pin(f,'score',0,0),scope.getColor({Score:score},'score',0,0));checks++;
}
for(const year of ['', 'bad','1850','1900','1950','1850s','2100']){
 const f=Array(12).fill('');f[2]=year;
 for(const range of [[1850,1950],[1900,1900],[0,0]]){assert.equal(colour.pin(f,'year',...range),scope.getColor({Year:year},'year',...range));checks++;}
}
for(let count=1;count<=20;count++)for(let i=0;i<count;i++){assert.equal(colour.segment(i,count),scope.segmentColor(i,count));checks++;}
assert.equal(colour.segment(0,1),'#ffff00');assert.equal(colour.segment(0,3),'#00ff00');assert.equal(colour.segment(1,3),'#ffff00');assert.equal(colour.segment(2,3),'#ff0000');
console.log(`PASS ${checks} colour comparisons against actual desktop functions; single segment and green/yellow/red anchors`);
