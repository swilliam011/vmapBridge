package uk.vmap.companion;

import java.io.*;
import java.util.*;
import java.util.zip.*;
import javax.xml.parsers.*;
import org.xml.sax.*;
import org.xml.sax.helpers.DefaultHandler;

/** Reads the PC's twelve-column sheet and optional VMapPaths mobile-export sheet. */
public final class WorkbookReader {
    public static final String[] HEADERS = {"ID","Title","Year","Latitude","Longitude","Description","Info","Search","Score","Sight","SightLat","SightLon"};
    public static final long MAX_FILE = 32L * 1024 * 1024;
    private static final long MAX_XML = 64L * 1024 * 1024;
    public static final class Pin {
        public final String[] fields;
        public final double lat, lon;
        public final boolean route;
        Pin(String[] f, boolean r) throws IOException {
            fields = f; route = r;
            try { lat = Double.parseDouble(f[3].trim()); lon = Double.parseDouble(f[4].trim()); }
            catch (NumberFormatException e) { throw new IOException("Invalid coordinates for pin " + f[0]); }
            if (!Double.isFinite(lat) || !Double.isFinite(lon) || Math.abs(lat)>90 || Math.abs(lon)>180)
                throw new IOException("Coordinates out of range for pin " + f[0]);
        }
    }
    public static final class Path {
        public String id, title;
        public final TreeMap<Integer, Pin> nodes = new TreeMap<>();
        public final TreeMap<Integer, String> colours = new TreeMap<>();
    }
    public static final class MapData {
        public final List<Pin> pins = new ArrayList<>();
        public final LinkedHashMap<String, Path> paths = new LinkedHashMap<>();
        public boolean pathsIncluded;
    }
    public static MapData read(File file) throws Exception {
        if (file.length()>MAX_FILE) throw new IOException("Spreadsheet exceeds 32 MB.");
        try (ZipFile zip = new ZipFile(file)) {
            if (zip.size()>10000) throw new IOException("Too many workbook entries.");
            Map<String,String> relationships = new HashMap<>();
            xml(zip,"xl/_rels/workbook.xml.rels",new DefaultHandler(){
                public void startElement(String u,String l,String q,Attributes a) throws SAXException {
                    if (l.equals("Relationship") && !"External".equals(a.getValue("TargetMode")))
                        relationships.put(a.getValue("Id"),a.getValue("Target"));
                }
            });
            Map<String,String> sheets = new LinkedHashMap<>();
            xml(zip,"xl/workbook.xml",new DefaultHandler(){
                public void startElement(String u,String l,String q,Attributes a) {
                    if(l.equals("sheet")) sheets.put(a.getValue("name"),a.getValue("http://schemas.openxmlformats.org/officeDocument/2006/relationships","id"));
                }
            });
            if(sheets.isEmpty()) throw new IOException("Workbook has no worksheets.");
            List<String> strings = new ArrayList<>();
            if(zip.getEntry("xl/sharedStrings.xml")!=null) xml(zip,"xl/sharedStrings.xml",new DefaultHandler(){
                StringBuilder text; boolean inText;
                public void startElement(String u,String l,String q,Attributes a) { if(l.equals("si")) text=new StringBuilder(); if(l.equals("t")) inText=true; }
                public void characters(char[] c,int s,int n) throws SAXException { if(inText && text!=null) { text.append(c,s,n); if(text.length()>1000000) throw new SAXException("Cell text too large."); } }
                public void endElement(String u,String l,String q) throws SAXException { if(l.equals("t")) inText=false; if(l.equals("si")) { strings.add(text.toString()); if(strings.size()>250000) throw new SAXException("Too many strings."); } }
            });
            MapData result = new MapData();
            String first = sheets.keySet().iterator().next();
            List<String[]> rows = rows(zip, sheetPath(relationships.get(sheets.get(first))), strings, 12);
            requireHeaders(rows,HEADERS);
            for(int i=1;i<rows.size();i++) if(!empty(rows.get(i))) result.pins.add(new Pin(rows.get(i),false));
            if(sheets.containsKey("VMapPaths")) {
                result.pathsIncluded=true;
                String[] pathHeaders = new String[16];
                System.arraycopy(new String[]{"PathID","PathTitle","Order","IsRouteNode"},0,pathHeaders,0,4);
                System.arraycopy(HEADERS,0,pathHeaders,4,12);
                rows = rows(zip,sheetPath(relationships.get(sheets.get("VMapPaths"))),strings,17);
                requireHeaders(rows,pathHeaders);
                boolean coloured=rows.get(0)[16].equals("SegmentColor");
                for(int i=1;i<rows.size();i++) {
                    String[] r=rows.get(i); if(empty(r)) continue;
                    if(r[0].isEmpty()) throw new IOException("Path ID is missing.");
                    Path path=result.paths.computeIfAbsent(r[0],k->{Path p=new Path();p.id=k;p.title=r[1];return p;});
                    int order;
                    try { order=Integer.parseInt(r[2]); } catch(NumberFormatException e) { throw new IOException("Invalid path order."); }
                    if(order<0 || path.nodes.containsKey(order)) throw new IOException("Duplicate or invalid path order.");
                    boolean route=r[3].equals("1") || r[3].equalsIgnoreCase("true");
                    path.nodes.put(order,new Pin(Arrays.copyOfRange(r,4,16),route));
                    if(coloured && !r[16].isEmpty()) {if(!r[16].matches("#[0-9a-fA-F]{6}"))throw new IOException("Invalid path segment colour.");path.colours.put(order,r[16]);}
                }
            }
            return result;
        }
    }
    private static boolean empty(String[] row) { for(String v:row) if(!v.trim().isEmpty()) return false; return true; }
    private static void requireHeaders(List<String[]> rows,String[] headers) throws IOException {
        if(rows.isEmpty()) throw new IOException("Missing VMap column headers.");
        for(int i=0;i<headers.length;i++) if(!headers[i].equalsIgnoreCase(rows.get(0)[i].trim())) throw new IOException("Expected VMap column: "+headers[i]);
    }
    private static String sheetPath(String target) throws IOException {
        if(target==null || target.contains("..") || target.contains("\\")) throw new IOException("Invalid worksheet reference.");
        return target.startsWith("/") ? target.substring(1) : "xl/"+target;
    }
    private static List<String[]> rows(ZipFile zip,String name,List<String> strings,int width) throws Exception {
        List<String[]> rows=new ArrayList<>();
        xml(zip,name,new DefaultHandler(){
            String[] row; int col; String type; StringBuilder value; boolean capture;
            public void startElement(String u,String l,String q,Attributes a) throws SAXException {
                if(l.equals("row")) { row=new String[width];Arrays.fill(row,"");col=-1; }
                if(l.equals("c")) {
                    String ref=a.getValue("r"); int n=0;
                    if(ref!=null) { for(char ch:ref.toCharArray()) { if(ch<'A'||ch>'Z') break; n=n*26+ch-'A'+1; } col=n-1; } else col++;
                    type=a.getValue("t");value=new StringBuilder();
                }
                if(l.equals("v")||l.equals("t")) capture=true;
            }
            public void characters(char[] c,int s,int n) throws SAXException { if(capture && value!=null) { value.append(c,s,n);if(value.length()>1000000) throw new SAXException("Cell text too large."); } }
            public void endElement(String u,String l,String q) throws SAXException {
                if(l.equals("v")||l.equals("t")) capture=false;
                if(l.equals("c") && row!=null && col>=0 && col<width) {
                    String v=value.toString();
                    if("s".equals(type)) { try { v=strings.get(Integer.parseInt(v)); } catch(RuntimeException e) { throw new SAXException("Invalid shared string."); } }
                    row[col]=v;
                }
                if(l.equals("row")) { if(!empty(row)) rows.add(row); if(rows.size()>50001) throw new SAXException("Too many map rows (maximum 50,000)."); }
            }
        });
        return rows;
    }
    private static void xml(ZipFile zip,String name,DefaultHandler handler) throws Exception {
        ZipEntry entry=zip.getEntry(name); if(entry==null) throw new IOException("Missing workbook part: "+name);
        if(entry.getSize()>MAX_XML) throw new IOException("Workbook XML exceeds 64 MB.");
        SAXParserFactory factory=SAXParserFactory.newInstance();factory.setNamespaceAware(true);
        XMLReader reader=factory.newSAXParser().getXMLReader();
        reader.setFeature("http://xml.org/sax/features/external-general-entities",false);
        reader.setFeature("http://xml.org/sax/features/external-parameter-entities",false);
        reader.setProperty("http://xml.org/sax/properties/lexical-handler",new org.xml.sax.ext.DefaultHandler2(){
            public void startDTD(String n,String p,String s) throws SAXException { throw new SAXException("DTD is not allowed."); }
        });
        reader.setEntityResolver((publicId,systemId)->{throw new SAXException("External XML references are not allowed.");});
        reader.setContentHandler(handler);
        try(InputStream input=new FilterInputStream(zip.getInputStream(entry)) {
            long remaining=MAX_XML;
            public int read() throws IOException { int value=super.read(); if(value!=-1 && --remaining<0) throw new IOException("Workbook XML too large.");return value; }
            public int read(byte[] b,int off,int len) throws IOException { int n=in.read(b,off,len);if(n>0 && (remaining-=n)<0) throw new IOException("Workbook XML too large.");return n; }
        }) { reader.parse(new InputSource(input)); }
    }
}
