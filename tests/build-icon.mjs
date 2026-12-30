// Run with node tests/build-icon.mjs after editing the vector master.
import {readFile,writeFile} from 'node:fs/promises';
import {chromium} from 'playwright-core';

const svg=await readFile(new URL('../web/spartan.svg',import.meta.url),'utf8');
const sizes=[16,20,24,32,40,48,64,128,256];
const header=Buffer.alloc(6+16*sizes.length);
header.writeUInt16LE(1,2);
header.writeUInt16LE(sizes.length,4);
const frames=[header];
const browser=await chromium.launch({channel:'chrome'});
try {
  const page=await browser.newPage();
  let offset=header.length;
  for(const [i,size] of sizes.entries()){
    const data=await page.evaluate(async ({svg,size})=>{
      const img=new Image();
      img.src='data:image/svg+xml;charset=utf-8,'+encodeURIComponent(svg);
      await img.decode();
      const canvas=document.createElement('canvas');
      canvas.width=canvas.height=size;
      canvas.getContext('2d').drawImage(img,0,0,size,size);
      return canvas.toDataURL().split(',')[1];
    },{svg,size});
    const png=Buffer.from(data,'base64'), entry=6+i*16;
    header[entry]=header[entry+1]=size%256;
    header.writeUInt16LE(1,entry+4);
    header.writeUInt16LE(32,entry+6);
    header.writeUInt32LE(png.length,entry+8);
    header.writeUInt32LE(offset,entry+12);
    frames.push(png);
    offset+=png.length;
  }
  await writeFile(new URL('../Spartan.ico',import.meta.url),Buffer.concat(frames));
} finally { await browser.close(); }
