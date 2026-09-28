package uk.vmap.companion;

import android.Manifest;
import android.app.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.graphics.Bitmap;
import android.graphics.drawable.GradientDrawable;
import android.view.Gravity;
import android.view.View;
import android.location.*;
import android.net.Uri;
import android.os.*;
import android.provider.OpenableColumns;
import android.webkit.*;
import android.widget.*;
import org.json.*;
import java.io.*;
import java.util.*;
import java.util.concurrent.*;

// Personal English-language companion. All map text is inserted with textContent,
// scripts are packaged locally, file access is off, and no JavaScript bridge is exposed.
@android.annotation.SuppressLint({"SetTextI18n", "SetJavaScriptEnabled"})
public final class MainActivity extends Activity implements LocationListener {
    private WebView web;
    private TextView status, legendText, imageStatus;
    private Button load, colour;
    private LinearLayout details;
    private ScrollView lower;
    private ImageView thumbnail;
    private View ramp;
    private ThumbnailStore thumbnails;
    private final ExecutorService imageWorker=Executors.newSingleThreadExecutor();
    private Future<?> imageTask;
    private int selectionRevision;
    private boolean byScore=true;
    private int minYear,maxYear;
    private Map<String,Detail> detailItems=new HashMap<>();
    private record Detail(WorkbookReader.Pin pin,String path) {}
    private final ExecutorService worker=Executors.newSingleThreadExecutor();
    private LocationManager locations;
    private boolean ready, active, locating, recenter;
    private Location lastLocation;
    private String mapJson, mapStatus="No map loaded.";
    private static final int OPEN=10, GPS=11;
    private static final String ORIGIN="https://appassets.androidplatform.net/";

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().setStatusBarColor(Color.rgb(23,61,53));
        getWindow().setNavigationBarColor(Color.rgb(23,61,53));
        LinearLayout root=new LinearLayout(this);root.setOrientation(LinearLayout.VERTICAL);root.setBackgroundColor(Color.WHITE);
        web=new WebView(this);
        LinearLayout.LayoutParams mapLayout=new LinearLayout.LayoutParams(-1,1);mapLayout.gravity=Gravity.CENTER_HORIZONTAL;root.addView(web,mapLayout);
        root.addOnLayoutChangeListener((v,l,t,r,b,ol,ot,or,ob)->{
            int side=Math.min(r-l,Math.max(dp(160),b-t-dp(180)));
            if(web.getLayoutParams().height!=side) {LinearLayout.LayoutParams p=(LinearLayout.LayoutParams)web.getLayoutParams();p.width=side;p.height=side;web.setLayoutParams(p);script("map.invalidateSize()");}
        });
        lower=new ScrollView(this);root.addView(lower,new LinearLayout.LayoutParams(-1,0,1));
        LinearLayout panel=new LinearLayout(this);panel.setOrientation(LinearLayout.VERTICAL);lower.addView(panel);
        LinearLayout bar=new LinearLayout(this);bar.setPadding(8,4,8,4);
        load=button("Load map",bar,()->open());
        button("Fit map",bar,()->script("fitMap()"));
        button("My location",bar,()->locate());
        panel.addView(bar);
        LinearLayout modes=new LinearLayout(this);modes.setPadding(8,0,8,0);
        colour=button("Colour: Score",modes,()->{byScore=!byScore;updateLegend();script("setColourMode("+JSONObject.quote(byScore?"score":"year")+")");});
        button("Zoom +",modes,()->script("map.zoomIn()"));button("Zoom −",modes,()->script("map.zoomOut()"));panel.addView(modes);
        ramp=new View(this);LinearLayout.LayoutParams rampSize=new LinearLayout.LayoutParams(-1,dp(8));rampSize.setMargins(dp(16),dp(6),dp(16),0);panel.addView(ramp,rampSize);
        legendText=text("",12);panel.addView(legendText);updateLegend();
        status=text(mapStatus,13);panel.addView(status);
        details=new LinearLayout(this);details.setOrientation(LinearLayout.VERTICAL);details.setPadding(dp(16),dp(6),dp(16),dp(20));panel.addView(details);
        setContentView(root);thumbnails=new ThumbnailStore(getCacheDir());
        web.getSettings().setJavaScriptEnabled(true);
        web.getSettings().setAllowFileAccess(false);web.getSettings().setAllowContentAccess(false);
        web.getSettings().setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        web.getSettings().setUserAgentString(web.getSettings().getUserAgentString()+" VMapCompanion/1.0");
        web.setWebViewClient(new WebViewClient(){
            @Override public WebResourceResponse shouldInterceptRequest(WebView v,WebResourceRequest request) {
                Uri uri=request.getUrl();
                if("appassets.androidplatform.net".equals(uri.getHost())) {
                    String path=uri.getPath();
                    if(path==null || path.contains("..")) return blocked();
                    try {
                        String mime=path.endsWith(".js")?"application/javascript":path.endsWith(".css")?"text/css":path.endsWith(".png")?"image/png":"text/html";
                        return new WebResourceResponse(mime,"UTF-8",getAssets().open(path.substring(1)));
                    } catch(IOException e) { return blocked(); }
                }
                if("https".equals(uri.getScheme()) && "tile.openstreetmap.org".equals(uri.getHost())) return null;
                return blocked();
            }
            @Override public boolean shouldOverrideUrlLoading(WebView view,WebResourceRequest request) {
                Uri target=request.getUrl();
                if("vmap".equals(target.getScheme()) && "select".equals(target.getHost()) && (ORIGIN+"index.html").equals(view.getUrl())) {
                    String key=target.getQueryParameter("key");Detail item=detailItems.get(key);if(item!=null)showDetails(item);return true;
                }
                if(request.hasGesture() && "https".equals(request.getUrl().getScheme())) {
                    try { startActivity(new Intent(Intent.ACTION_VIEW,request.getUrl())); } catch(ActivityNotFoundException ignored) { status.setText("No browser available."); }
                }
                return true;
            }
            @Override public void onPageFinished(WebView view,String url) { ready=true; render(); }
        });
        locations=(LocationManager)getSystemService(LOCATION_SERVICE);
        web.loadUrl(ORIGIN+"index.html");
        File saved=new File(getFilesDir(),"map.xlsx");
        if(saved.exists()) parse(saved,getPreferences(0).getString("name","Map"),false);
    }
    private WebResourceResponse blocked() { return new WebResourceResponse("text/plain","UTF-8",new ByteArrayInputStream(new byte[0])); }
    private int dp(int value) {return Math.round(value*getResources().getDisplayMetrics().density);}
    private TextView text(String value,int size) {TextView t=new TextView(this);t.setText(value);t.setTextSize(size);t.setTextColor(Color.rgb(23,61,53));t.setPadding(dp(16),dp(3),dp(16),dp(5));return t;}
    private void updateLegend() {
        colour.setText(byScore?"Colour: Score":"Colour: Year");
        ramp.setBackground(new GradientDrawable(GradientDrawable.Orientation.LEFT_RIGHT,byScore?new int[]{Color.rgb(112,94,82),Color.rgb(255,215,0)}:new int[]{Color.BLACK,Color.WHITE}));
        legendText.setText(byScore?"Score 1 → 10   ·   Grey = unknown":"Year "+minYear+" → "+maxYear+"   ·   Grey = unknown");
    }
    private void clearDetails() {selectionRevision++;if(imageTask!=null)imageTask.cancel(true);details.removeAllViews();}
    private void showDetails(Detail item) {
        clearDetails();int revision=selectionRevision;
        WorkbookReader.Pin pin=item.pin;
        if(pin==null) {details.addView(text(item.path,20));return;}
        TextView heading=text(pin.fields[1].isEmpty()?pin.fields[0]:pin.fields[1],20);heading.setPadding(0,0,0,dp(8));details.addView(heading);
        if(item.path!=null)details.addView(text(item.path,13));
        String url=ThumbnailStore.findUrl(pin.fields);
        thumbnail=new ImageView(this);thumbnail.setContentDescription("Pin thumbnail");thumbnail.setScaleType(ImageView.ScaleType.FIT_CENTER);thumbnail.setVisibility(View.GONE);details.addView(thumbnail,new LinearLayout.LayoutParams(-1,dp(160)));
        imageStatus=text(url==null?"No image URL.":"Loading thumbnail…",12);details.addView(imageStatus);
        for(int i=0;i<pin.fields.length;i++) {if(i==1||pin.fields[i].isEmpty())continue;TextView field=text(WorkbookReader.HEADERS[i]+"\n"+pin.fields[i],14);field.setPadding(0,dp(5),0,dp(7));field.setTextIsSelectable(true);details.addView(field);}
        lower.smoothScrollTo(0,0);
        if(url!=null)imageTask=imageWorker.submit(()->{
            try {Bitmap image=thumbnails.get(url);runOnUiThread(()->{if(isDestroyed()||revision!=selectionRevision){image.recycle();return;}thumbnail.setImageBitmap(image);thumbnail.setVisibility(View.VISIBLE);imageStatus.setText("Thumbnail · "+image.getWidth()+" × "+image.getHeight());});}
            catch(Exception e) {runOnUiThread(()->{if(!isDestroyed()&&revision==selectionRevision)imageStatus.setText(e.getMessage()==null?"No image available.":e.getMessage());});}
        });
    }
    private Button button(String label,LinearLayout parent,Runnable action) { Button b=new Button(this);b.setText(label);b.setAllCaps(false);b.setTextSize(14);parent.addView(b,new LinearLayout.LayoutParams(0,-2,1));b.setOnClickListener(v->action.run());return b; }
    private void open() {
        Intent intent=new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*");
        intent.putExtra(Intent.EXTRA_MIME_TYPES,new String[]{"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet","application/octet-stream"});
        try { startActivityForResult(intent,OPEN); } catch(ActivityNotFoundException e) { status.setText("No file picker available."); }
    }
    @Override protected void onActivityResult(int request,int result,Intent data) {
        super.onActivityResult(request,result,data);
        if(request!=OPEN || result!=RESULT_OK || data==null || data.getData()==null) return;
        Uri uri=data.getData();load.setEnabled(false);status.setText("Loading map…");
        worker.execute(()->{
            File temp=new File(getFilesDir(),"import.xlsx");
            try {
                String name="Map.xlsx";
                try(android.database.Cursor c=getContentResolver().query(uri,new String[]{OpenableColumns.DISPLAY_NAME},null,null,null)) { if(c!=null && c.moveToFirst()) name=c.getString(0); }
                try(InputStream in=getContentResolver().openInputStream(uri);OutputStream out=new FileOutputStream(temp)) {
                    if(in==null) throw new IOException("Cannot open file.");
                    byte[] buffer=new byte[32768];long count=0;int n;
                    while((n=in.read(buffer))!=-1) { count+=n;if(count>WorkbookReader.MAX_FILE) throw new IOException("Spreadsheet exceeds 32 MB.");out.write(buffer,0,n); }
                }
                loadParsed(temp,name,true);
            } catch(Exception e) { failed(e); } finally { temp.delete(); }
        });
    }
    private void parse(File file,String name,boolean persist) { load.setEnabled(false);worker.execute(()->{try {loadParsed(file,name,persist);}catch(Exception e){failed(e);}}); }
    private void loadParsed(File file,String name,boolean persist) throws Exception {
        WorkbookReader.MapData data=WorkbookReader.read(file);
        Map<String,Detail> items=new HashMap<>();int key=0;
        JSONObject json=new JSONObject();JSONArray pins=new JSONArray(),paths=new JSONArray();
        int minimum=Integer.MAX_VALUE,maximum=Integer.MIN_VALUE;
        for(WorkbookReader.Pin p:data.pins) {
            String id="pin"+(key++);items.put(id,new Detail(p,null));pins.put(pinJson(p).put("key",id));
            try {int year=Integer.parseInt(p.fields[2].trim());minimum=Math.min(minimum,year);maximum=Math.max(maximum,year);}catch(NumberFormatException ignored){}
        }
        for(WorkbookReader.Path p:data.paths.values()) {
            JSONObject path=new JSONObject();path.put("title",p.title);path.put("id",p.id);String pathKey="path"+(key++);items.put(pathKey,new Detail(null,p.title.isEmpty()?p.id:p.title));path.put("key",pathKey);
            JSONArray nodes=new JSONArray(),colours=new JSONArray();
            for(var entry:p.nodes.entrySet()) {WorkbookReader.Pin n=entry.getValue();String id="node"+(key++);items.put(id,new Detail(n,p.title));nodes.put(pinJson(n).put("key",id));colours.put(p.colours.getOrDefault(entry.getKey(),""));}
            path.put("nodes",nodes);path.put("colours",colours);paths.put(path);
        }
        json.put("pins",pins);json.put("paths",paths);
        int min=minimum==Integer.MAX_VALUE?0:minimum,max=maximum==Integer.MIN_VALUE?0:maximum;json.put("minYear",min);json.put("maxYear",max);
        if(persist) {
            java.nio.file.Files.move(file.toPath(),new File(getFilesDir(),"map.xlsx").toPath(),java.nio.file.StandardCopyOption.REPLACE_EXISTING);
            getPreferences(0).edit().putString("name",name).apply();
        }
        String message=name+" · "+data.pins.size()+" pins · "+(data.pathsIncluded?data.paths.size()+" paths":"no embedded paths");
        String serialized=json.toString();
        runOnUiThread(()->{if(isDestroyed())return;clearDetails();detailItems=items;minYear=min;maxYear=max;updateLegend();mapJson=serialized;mapStatus=message;status.setText(message);load.setEnabled(true);render();});
    }
    private JSONObject pinJson(WorkbookReader.Pin pin) throws JSONException { JSONObject o=new JSONObject();o.put("fields",new JSONArray(Arrays.asList(pin.fields)));o.put("lat",pin.lat);o.put("lon",pin.lon);o.put("route",pin.route);return o; }
    private void failed(Exception e) { runOnUiThread(()->{if(isDestroyed())return;load.setEnabled(true);status.setText("Load failed: "+(e.getMessage()==null?"Invalid spreadsheet.":e.getMessage()));}); }
    private void script(String js) { if(ready) web.evaluateJavascript(js,null); }
    private void render() { if(mapJson!=null) script("showMap(JSON.parse("+JSONObject.quote(mapJson)+"));setColourMode("+JSONObject.quote(byScore?"score":"year")+")"); if(lastLocation!=null) showLocation(lastLocation,false); }
    private boolean permitted() { return checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION)==PackageManager.PERMISSION_GRANTED || checkSelfPermission(Manifest.permission.ACCESS_COARSE_LOCATION)==PackageManager.PERMISSION_GRANTED; }
    private void locate() {
        locating=true;recenter=true;
        if(!permitted()) { requestPermissions(new String[]{Manifest.permission.ACCESS_FINE_LOCATION,Manifest.permission.ACCESS_COARSE_LOCATION},GPS);return; }
        startLocation();
        if(lastLocation!=null && SystemClock.elapsedRealtimeNanos()-lastLocation.getElapsedRealtimeNanos()<120_000_000_000L) {showLocation(lastLocation,true);recenter=false;}
    }
    @Override public void onRequestPermissionsResult(int r,String[] p,int[] grants) { super.onRequestPermissionsResult(r,p,grants);if(r==GPS) { if(permitted()) startLocation();else {locating=false;status.setText("Location permission denied. Map remains available.");} } }
    private void startLocation() {
        if(!active || !locating || !permitted()) return;
        try {
            locations.removeUpdates(this);boolean enabled=false;
            for(String provider:new String[]{LocationManager.GPS_PROVIDER,LocationManager.NETWORK_PROVIDER}) {
                if(locations.isProviderEnabled(provider)) {
                    if(provider.equals(LocationManager.GPS_PROVIDER) && checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION)!=PackageManager.PERMISSION_GRANTED) continue;
                    locations.requestLocationUpdates(provider,2000,2,this);enabled=true;
                }
            }
            status.setText(enabled?"Waiting for current location…":"Location is off or unavailable.");
        } catch(SecurityException e) { status.setText("Location permission unavailable."); }
    }
    @Override public void onLocationChanged(Location location) { if(!active)return;lastLocation=location;showLocation(location,recenter);recenter=false;status.setText(mapStatus+" · Location ±"+Math.round(location.getAccuracy())+" m"); }
    private void showLocation(Location l,boolean center) { script(String.format(Locale.US,"showLocation(%.8f,%.8f,%.1f,%s)",l.getLatitude(),l.getLongitude(),l.getAccuracy(),center)); }
    @Override public void onProviderDisabled(String p) { lastLocation=null;script("clearLocation()");status.setText("Location provider disabled."); }
    @Override public void onProviderEnabled(String p) { startLocation(); }
    @Override public void onStatusChanged(String p,int s,Bundle b) { }
    @Override protected void onResume() { super.onResume();active=true;if(web!=null)web.onResume();startLocation(); }
    @Override protected void onPause() { active=false;locations.removeUpdates(this);lastLocation=null;script("clearLocation()");web.onPause();super.onPause(); }
    @Override protected void onDestroy() { selectionRevision++;worker.shutdownNow();imageWorker.shutdownNow();web.destroy();super.onDestroy(); }
}
