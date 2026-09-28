package uk.vmap.companion;

import android.graphics.*;
import android.text.Html;
import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.*;
import java.util.regex.*;

/** Click-only preview loader. Never writes source images or web pages to disk. */
final class ThumbnailStore {
    static final int MAX_SIDE=320, MAX_IMAGE=6*1024*1024, MAX_HTML=1024*1024;
    private final File directory;
    ThumbnailStore(File cache) { directory=new File(cache,"thumbnails");directory.mkdirs(); }
    static String findUrl(String[] fields) {
        Pattern url=Pattern.compile("https?://[^\\s<>\"']+",Pattern.CASE_INSENSITIVE);
        for(int index:new int[]{6,7,9,5}) { Matcher match=url.matcher(fields[index]);if(match.find())return match.group().replaceAll("[.,;]+$",""); }
        return null;
    }
    Bitmap get(String source) throws Exception {
        StringBuilder hash=new StringBuilder();
        for(byte b:MessageDigest.getInstance("SHA-256").digest(source.getBytes(StandardCharsets.UTF_8))) hash.append(String.format(Locale.ROOT,"%02x",b));
        File file=new File(directory,hash+".jpg");
        if(file.exists()) { Bitmap cached=BitmapFactory.decodeFile(file.getPath());if(cached!=null) {file.setLastModified(System.currentTimeMillis());android.util.Log.i("VMapThumbnail","cache-hit "+cached.getWidth()+"x"+cached.getHeight());return cached;}file.delete(); }
        long deadline=System.nanoTime()+30_000_000_000L;
        Response response=fetch(new URL(https(source)),deadline);
        if(response.html) {
            String html=new String(response.bytes,StandardCharsets.UTF_8);
            String image=metadataImage(html);
            if(image==null) throw new IOException("No preview image on this page.");
            response=fetch(new URL(response.url,Html.fromHtml(image,Html.FROM_HTML_MODE_LEGACY).toString()),deadline);
        }
        if(response.html) throw new IOException("Preview URL is not an image.");
        check(deadline);
        Bitmap small=decode(response.bytes);
        check(deadline);
        File temp=new File(directory,hash+".tmp");
        try(OutputStream out=new FileOutputStream(temp)) { if(!small.compress(Bitmap.CompressFormat.JPEG,75,out))throw new IOException("Cannot cache thumbnail."); }
        try { java.nio.file.Files.move(temp.toPath(),file.toPath(),java.nio.file.StandardCopyOption.REPLACE_EXISTING); }
        finally { temp.delete(); }
        trim();
        android.util.Log.i("VMapThumbnail","cached "+small.getWidth()+"x"+small.getHeight()+" "+file.length()+" bytes");
        return small;
    }
    static Bitmap decode(byte[] bytes) throws IOException {
        BitmapFactory.Options options=new BitmapFactory.Options();options.inJustDecodeBounds=true;
        BitmapFactory.decodeByteArray(bytes,0,bytes.length,options);
        if(options.outWidth<=0 || options.outHeight<=0 || options.outWidth>30000 || options.outHeight>30000 || (long)options.outWidth*options.outHeight>100_000_000L) throw new IOException("Unsupported or oversized image.");
        options.inSampleSize=1;
        while(Math.max(options.outWidth,options.outHeight)/options.inSampleSize>640) options.inSampleSize*=2;
        options.inJustDecodeBounds=false;
        Bitmap decoded=BitmapFactory.decodeByteArray(bytes,0,bytes.length,options);
        if(decoded==null)throw new IOException("Unsupported image format.");
        float scale=Math.min(1f,MAX_SIDE/(float)Math.max(decoded.getWidth(),decoded.getHeight()));
        Bitmap small=Bitmap.createScaledBitmap(decoded,Math.max(1,Math.round(decoded.getWidth()*scale)),Math.max(1,Math.round(decoded.getHeight()*scale)),true);
        if(small!=decoded)decoded.recycle();
        return small;
    }
    private static String https(String source) {return source.regionMatches(true,0,"http://",0,7)?"https://"+source.substring(7):source;}
    static String metadataImage(String html) {
        Pattern tag=Pattern.compile("<meta\\s+[^>]{0,16384}>",Pattern.CASE_INSENSITIVE);
        Pattern attr=Pattern.compile("([\\w:-]+)\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)'|([^\\s>]+))");
        Map<String,String> images=new HashMap<>();Matcher tags=tag.matcher(html);
        while(tags.find()) {Map<String,String> attributes=new HashMap<>();Matcher attrs=attr.matcher(tags.group());while(attrs.find())attributes.put(attrs.group(1).toLowerCase(Locale.ROOT),attrs.group(2)!=null?attrs.group(2):attrs.group(3)!=null?attrs.group(3):attrs.group(4));String key=attributes.getOrDefault("property",attributes.getOrDefault("name",""));if(attributes.containsKey("content"))images.putIfAbsent(key.toLowerCase(Locale.ROOT),attributes.get("content"));}
        for(String key:new String[]{"og:image:secure_url","og:image","twitter:image","twitter:image:src"}) {String value=images.get(key);if(value!=null&&!value.trim().isEmpty())return value.trim();}
        return null;
    }
    private record Response(URL url,byte[] bytes,boolean html) {}
    private static Response fetch(URL start,long deadline) throws Exception {
        URL url=start;
        for(int redirect=0;redirect<=3;redirect++) {
            check(deadline);
            url=new URL(https(url.toString()));
            if(!url.getProtocol().equals("https")||url.getUserInfo()!=null)throw new IOException("Unsupported image URL.");
            // Spreadsheet links cannot be used to query local services on the phone/LAN.
            for(InetAddress ip:InetAddress.getAllByName(url.getHost())) if(ip.isAnyLocalAddress()||ip.isLoopbackAddress()||ip.isLinkLocalAddress()||ip.isSiteLocalAddress()||ip.isMulticastAddress())throw new IOException("Local image URLs are not supported.");
            HttpURLConnection connection=(HttpURLConnection)url.openConnection();
            connection.setConnectTimeout(8000);connection.setReadTimeout(8000);connection.setInstanceFollowRedirects(false);connection.setUseCaches(false);
            connection.setRequestProperty("User-Agent","VMapCompanion/1.0 (on-demand image preview)");
            try {
                int code=connection.getResponseCode();
                if(code>=300&&code<400) {String next=connection.getHeaderField("Location");if(next==null)throw new IOException("Invalid image redirect.");url=new URL(url,next);continue;}
                if(code!=200)throw new IOException("Image unavailable (HTTP "+code+").");
                String type=connection.getContentType();type=type==null?"":type.toLowerCase(Locale.ROOT);
                boolean html=type.contains("text/html")||type.contains("application/xhtml");
                int limit=html?MAX_HTML:MAX_IMAGE;
                if(connection.getContentLengthLong()>limit)throw new IOException("Image or page exceeds download limit.");
                try(InputStream in=connection.getInputStream();ByteArrayOutputStream out=new ByteArrayOutputStream()) {
                    byte[] bytes=new byte[8192];int n;
                    while((n=in.read(bytes))!=-1) {check(deadline);if(out.size()+n>limit)throw new IOException("Image or page exceeds download limit.");out.write(bytes,0,n);}
                    return new Response(url,out.toByteArray(),html);
                }
            } finally {connection.disconnect();}
        }
        throw new IOException("Too many image redirects.");
    }
    private static void check(long deadline) throws InterruptedIOException {if(Thread.currentThread().isInterrupted()||System.nanoTime()>deadline)throw new InterruptedIOException("Thumbnail request cancelled or timed out.");}
    void trim() {
        File[] files=directory.listFiles((d,n)->n.endsWith(".jpg"));if(files==null)return;
        Arrays.sort(files,Comparator.comparingLong(File::lastModified));long bytes=0;for(File f:files)bytes+=f.length();int count=files.length;
        for(File f:files) {if(bytes<=16*1024*1024 && count<=128)break;long size=f.length();if(f.delete()){bytes-=size;count--;}}
    }
}
