'use strict';
const map=L.map('map',{zoomControl:false}).setView([54,-2],6);
const tiles=L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png',{maxZoom:19,attribution:'© <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors'}).addTo(map);
let tileFailure=false;
tiles.on('loading',()=>{tileFailure=false;});
tiles.on('tileerror',()=>{tileFailure=true;document.getElementById('tileStatus').hidden=false;});
tiles.on('load',()=>{document.getElementById('tileStatus').hidden=!tileFailure;});
let content=L.featureGroup().addTo(map),locationDot,accuracyRing,currentData,colourMode='score',pinMarkers=[],selected;
function select(key,marker){if(selected)selected.setStyle({weight:2});selected=marker;if(marker)marker.setStyle({weight:4});window.location.href='vmap://select?key='+encodeURIComponent(key);}
function marker(p,path){const m=L.circleMarker([p.lat,p.lon],{radius:p.route?4:9,color:'#333',weight:2,fillColor:p.route?'#222':path?'#fff':VMapColours.pin(p.fields,colourMode,currentData.minYear,currentData.maxYear),fillOpacity:1}).addTo(content);if(!p.route)m.on('click',()=>select(p.key,m));if(!path)pinMarkers.push({pin:p,marker:m});}
function showMap(data){content.clearLayers();currentData=data;pinMarkers=[];selected=null;data.paths.forEach(path=>{const count=path.nodes.length-1;for(let i=0;i<count;i++){const points=[path.nodes[i],path.nodes[i+1]].map(n=>[n.lat,n.lon]);L.polyline(points,{color:'#000',weight:10,interactive:false}).addTo(content);const colour=path.colours&&/^#[0-9a-f]{6}$/i.test(path.colours[i])?path.colours[i]:VMapColours.segment(i,count);L.polyline(points,{color:colour,weight:5,opacity:.9}).addTo(content).on('click',()=>select(path.key,null));}path.nodes.forEach(n=>marker(n,path));});data.pins.forEach(p=>marker(p,null));fitMap();}
function setColourMode(mode){colourMode=mode;if(!currentData)return;pinMarkers.forEach(p=>p.marker.setStyle({fillColor:VMapColours.pin(p.pin.fields,mode,currentData.minYear,currentData.maxYear)}));}
function fitMap(){if(content.getLayers().length)map.fitBounds(content.getBounds(),{padding:[30,30],maxZoom:16});}
function clearLocation(){if(locationDot)map.removeLayer(locationDot);if(accuracyRing)map.removeLayer(accuracyRing);locationDot=accuracyRing=null;}
function showLocation(lat,lon,accuracy,center){if(!locationDot){accuracyRing=L.circle([lat,lon],{radius:accuracy,color:'#1976d2',weight:1,fillOpacity:.1,interactive:false}).addTo(map);locationDot=L.circleMarker([lat,lon],{radius:7,color:'white',weight:3,fillColor:'#1976d2',fillOpacity:1}).addTo(map).bindPopup('My location');}locationDot.setLatLng([lat,lon]);accuracyRing.setLatLng([lat,lon]).setRadius(accuracy);locationDot.bringToFront();if(center)map.setView([lat,lon],Math.max(map.getZoom(),16));}
