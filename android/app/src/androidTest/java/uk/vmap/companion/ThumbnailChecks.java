package uk.vmap.companion;

import android.app.*;
import android.os.Bundle;
import android.graphics.Bitmap;
import java.io.*;

/** Runs on the physical Android runtime; never opens UI or fetches an image. */
public final class ThumbnailChecks extends Instrumentation {
    private int passed;
    private void check(boolean value,String message) {if(!value)throw new AssertionError(message);passed++;}
    @Override public void onCreate(Bundle args) {super.onCreate(args);start();}
    @Override public void onStart() {
        Bundle result=new Bundle();
        try {
            check("/picture.jpg".equals(ThumbnailStore.metadataImage("<meta content='/picture.jpg' property='og:image'>")),"reversed metadata attributes");
            check("https://example.com/a.jpg".equals(ThumbnailStore.metadataImage("<META NAME=twitter:image CONTENT=\"https://example.com/a.jpg\">")),"Twitter metadata");
            check("secure".equals(ThumbnailStore.metadataImage("<meta property='og:image' content='normal'><meta property='og:image:secure_url' content='secure'>")),"secure metadata precedence");
            check(ThumbnailStore.metadataImage("<html>No metadata</html>")==null,"no-image page");
            String[] fields=new String[12];java.util.Arrays.fill(fields,"");fields[6]="Details https://example.com/page";
            check("https://example.com/page".equals(ThumbnailStore.findUrl(fields)),"embedded URL extraction");
            fields[6]="None";check(ThumbnailStore.findUrl(fields)==null,"missing URL");
            Bitmap source=Bitmap.createBitmap(2400,1600,Bitmap.Config.ARGB_8888);source.eraseColor(0xff123456);
            ByteArrayOutputStream bytes=new ByteArrayOutputStream();source.compress(Bitmap.CompressFormat.PNG,100,bytes);source.recycle();
            Bitmap small=ThumbnailStore.decode(bytes.toByteArray());check(small.getWidth()==320 && small.getHeight()==213,"large image sampled to 320px");small.recycle();
            boolean invalid=false;try {ThumbnailStore.decode(new byte[]{1,2,3});}catch(IOException expected){invalid=true;}check(invalid,"unsupported image rejected");
            File root=new File(getTargetContext().getCacheDir(),"checks-"+System.nanoTime());ThumbnailStore store=new ThumbnailStore(root);File directory=new File(root,"thumbnails");
            for(int i=0;i<129;i++)try(FileOutputStream out=new FileOutputStream(new File(directory,i+".jpg"))){out.write(1);}
            store.trim();check(directory.listFiles().length==128,"thumbnail count bounded");
            for(File f:directory.listFiles())f.delete();
            try(RandomAccessFile file=new RandomAccessFile(new File(directory,"large.jpg"),"rw")){file.setLength(17L*1024*1024);}
            store.trim();check(directory.listFiles().length==0,"thumbnail cache byte limit");directory.delete();root.delete();
            result.putString("stream","PASS "+passed+" native thumbnail checks; no network requests.\n");finish(Activity.RESULT_OK,result);
        } catch(Throwable error) {result.putString("stream","FAIL "+error);finish(Activity.RESULT_CANCELED,result);}
    }
}
