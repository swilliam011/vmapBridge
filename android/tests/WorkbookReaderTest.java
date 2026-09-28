package uk.vmap.companion;

import java.io.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.*;
import java.util.zip.*;

/** Dependency-free JVM tests, also creates the disposable on-device fixture. */
public final class WorkbookReaderTest {
    static int passed;
    static void check(boolean v,String name) { if(!v)throw new AssertionError(name);System.out.println("PASS "+name);passed++; }
    static String cell(int index,String value) {return "<c r=\""+(char)('A'+index)+"1\" t=\"inlineStr\"><is><t>"+value.replace("&","&amp;").replace("<","&lt;")+"</t></is></c>";}
    static String row(String[] values) {StringBuilder b=new StringBuilder("<row>");for(int i=0;i<values.length;i++)b.append(cell(i,values[i]));return b.append("</row>").toString();}
    static String sheet(String body) { return "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>"+body+"</sheetData></worksheet>"; }
    static void zip(File file,String worksheet,String strings) throws Exception {
        Map<String,String> entries=new LinkedHashMap<>();
        entries.put("[Content_Types].xml","<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
        entries.put("_rels/.rels","<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        entries.put("xl/workbook.xml","<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Locations\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
        entries.put("xl/_rels/workbook.xml.rels","<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
        entries.put("xl/worksheets/sheet1.xml",worksheet);
        if(strings!=null)entries.put("xl/sharedStrings.xml",strings);
        try(ZipOutputStream out=new ZipOutputStream(new FileOutputStream(file))) { for(var entry:entries.entrySet()) {out.putNextEntry(new ZipEntry(entry.getKey()));out.write(entry.getValue().getBytes(StandardCharsets.UTF_8));out.closeEntry();} }
    }
    static void rejects(File f,String xml,String name) throws Exception {zip(f,xml,null);boolean fail=false;try{WorkbookReader.read(f);}catch(Exception e){fail=true;}check(fail,name);}
    public static void main(String[] args) throws Exception {
        if(args.length>1 && args[0].equals("--read")) {
            var data=WorkbookReader.read(new File(args[1]));
            System.out.printf("pins=%d paths=%d embedded=%s%n",data.pins.size(),data.paths.size(),data.pathsIncluded);
            if(args.length>2)check(data.pins.size()==Integer.parseInt(args[2]),"expected pin count");
            if(args.length>3)check(data.paths.size()==Integer.parseInt(args[3]),"expected path count");
            if(args.length>4 && args[4].equals("sample")) {
                var path=data.paths.get("p1");
                check(path.nodes.size()==3,"all path nodes exported");
                check(path.nodes.get(0).fields[1].equals("Start") && path.nodes.get(2).fields[1].equals("Finish"),"path node order preserved");
                check(path.nodes.get(1).route && !path.nodes.get(0).route,"route-node flag preserved");
                check(path.nodes.get(0).fields[6].equals("Start of walk"),"path information preserved");
                check(path.colours.get(0).equals("#00ff00") && path.colours.get(1).equals("#ff0000") && !path.colours.containsKey(2),"exported outgoing segment colours preserve order");
                check(data.pins.get(0).fields[5].contains("<script>"),"pin information survives mobile export");
            }
            return;
        }
        File dir=new File(args[0]);dir.mkdirs();File f=new File(dir,"reader-test.xlsx");
        String[] pin={"1","Canal & <bridge>","1890","53.4808","-2.2426","Multi-line\nDescription <script>alert(1)</script>","Information","Search text","5","Sight","53.48","-2.24"};
        String head=row(WorkbookReader.HEADERS);
        zip(f,sheet(head+row(pin)),null);
        var data=WorkbookReader.read(f);
        check(data.pins.size()==1,"inline strings and twelve columns");
        check(data.pins.get(0).fields[5].contains("<script>"),"literal special characters preserved");
        check(!data.pathsIncluded,"ordinary XLSX does not invent paths");
        zip(f,sheet(head+"<row><c r=\"A2\" t=\"s\"><v>0</v></c><c r=\"D2\"><v>0</v></c><c r=\"E2\"><v>0</v></c></row>"),"<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><si><r><t>rich</t></r><r><t> text</t></r></si></sst>");
        data=WorkbookReader.read(f);check(data.pins.get(0).fields[0].equals("rich text"),"rich shared strings and sparse cells");
        check(data.pins.get(0).lat==0 && data.pins.get(0).lon==0,"valid zero coordinates");
        pin[3]="NaN";rejects(f,sheet(head+row(pin)),"reject non-finite coordinates");
        pin[3]="91";rejects(f,sheet(head+row(pin)),"reject out-of-range coordinates");
        pin[3]="bad";rejects(f,sheet(head+row(pin)),"reject invalid coordinates");
        rejects(f,sheet(row(pin)),"reject wrong workbook headers");
        rejects(f,"<!DOCTYPE worksheet [<!ENTITY x 'boom'>]>"+sheet(head),"reject DTD entities");
        zip(f,sheet(head),null);check(WorkbookReader.read(f).pins.isEmpty(),"header-only empty map");
        pin[3]="53.4808";pin[1]="Canal bridge";
        File sample=new File(dir,"Phone Test.xlsx");
        // Give real row numbers for compatibility with desktop ClosedXML.
        String body=head.replace("<row>","<row r=\"1\">")+row(pin).replace("<row>","<row r=\"2\">").replace("1\" t=","2\" t=");
        zip(sample,sheet(body),null);
        File sidecar=new File(dir,"Phone Test_data");sidecar.mkdirs();
        Files.writeString(new File(sidecar,"paths.json").toPath(),"[{\"ID\":\"p1\",\"Title\":\"Canal walk\",\"Nodes\":[{\"ID\":\"n1\",\"Title\":\"Start\",\"Latitude\":53.479,\"Longitude\":-2.245,\"Info\":\"Start of walk\"},{\"ID\":\"n2\",\"Latitude\":53.480,\"Longitude\":-2.243,\"IsRouteNode\":true},{\"ID\":\"n3\",\"Title\":\"Finish\",\"Latitude\":53.482,\"Longitude\":-2.240}]}]");
        pin[1]="Direct image test";pin[2]="1900";pin[6]="https://ogp.me/logo.png";pin[8]="1";
        String first=row(pin).replace("<row>","<row r=\"2\">").replace("1\" t=","2\" t=");
        pin[0]="2";pin[1]="Webpage image test";pin[2]="2000";pin[3]="53.4818";pin[4]="-2.2410";pin[6]="https://ogp.me/";pin[8]="10";
        String second=row(pin).replace("<row>","<row r=\"3\">").replace("1\" t=","3\" t=");
        zip(new File(dir,"Photo Test.xlsx"),sheet(head.replace("<row>","<row r=\"1\">")+first+second),null);
        File photoSidecar=new File(dir,"Photo Test_data");photoSidecar.mkdirs();Files.copy(new File(sidecar,"paths.json").toPath(),new File(photoSidecar,"paths.json").toPath(),StandardCopyOption.REPLACE_EXISTING);
        System.out.println(passed+" tests passed.");
    }
}
