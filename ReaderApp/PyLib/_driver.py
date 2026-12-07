# -*- coding: utf-8 -*-
# 桥接驱动：调用 KindleUnpack(GPLv3) 核心函数，产出章节/目录/图片到虚拟文件系统
from _shim import *
import _shim

from mobi_sectioner import Sectionizer
from mobi_header import MobiHeader
from mobi_html import HTMLProcessor, XHTMLK8Processor
from mobi_k8proc import K8Processor
from mobi_ncx import ncxExtract
from mobi_utils import fromBase32


class _Files(object):
    def __init__(self, outdir):
        self.outdir = outdir
        self.mobi7dir = outdir + '/mobi7'
        self.imgdir = self.mobi7dir + '/Images'
        self.hdimgdir = outdir + '/HDImages'
        self.k8dir = outdir + '/mobi8'
        self.k8oebps = self.k8dir + '/OEBPS'
        self.k8text = self.k8oebps + '/Text'
        self.k8images = self.k8oebps + '/Images'
        self.k8styles = self.k8oebps + '/Styles'
        self.k8fonts = self.k8oebps + '/Fonts'
        self.outbase = outdir + '/book'

    def getInputFileBasename(self):
        return 'book'

    def makeK8Struct(self):
        pass

    def makeEPUB(self, *a):
        pass


def run(infile, outdir):
    files = _Files(outdir)
    sect = Sectionizer(infile)
    mh = MobiHeader(sect, 0)
    if mh.isEncrypted():
        raise Exception('DRM encrypted')
    metadata = mh.getMetaData()
    rscnames = {}
    result = {'title': '', 'chapters': [], 'toc': [], 'images': []}

    title = metadata.get('Updated_Title', metadata.get('Title', ['']))[0]
    result['title'] = unicode_str(title)

    if mh.isK8():
        rawML = mh.getRawML()
        k8 = K8Processor(mh, sect, files, False)
        k8.buildParts(rawML)
        proc = XHTMLK8Processor(rscnames, k8, None)
        used = proc.buildXHTML()
        # 收集写出的 xhtml/css/图片
        names = _host.vfsListdir(files.k8text)
        for nm in sorted(names):
            data = _host.vfsRead(files.k8text + '/' + nm)
            b = bytes()
            b._l = list(data)
            html = b.decode('utf-8', 'replace')
            result['chapters'].append({'name': nm, 'html': html})
        # 目录
        try:
            ncx = ncxExtract(mh, files)
            nd = ncx.parseNCX()
            for m in nd:
                fid = m.get('pos_fid', '')
                fn, idtag = k8.getIDTagByPosFid(fid.split(':')[3] if ':' in fid else fid, b'0000000000')
                result['toc'].append({'name': unicode_str(m.get('name', '')), 'file': unicode_str(fn), 'anchor': unicode_str(idtag)})
        except Exception as e:
            _host.log('ncx fail: ' + str(e))
    else:
        rawML = mh.getRawML()
        ncx = ncxExtract(mh, files)
        nd = ncx.parseNCX()
        proc = HTMLProcessor(files, metadata, rscnames)
        srctext = proc.findAnchors(rawML, nd, {})
        srctext, usedmap = proc.insertHREFS()
        b = bytes()
        b._l = list(srctext._l) if isinstance(srctext, bytes) else list(utf8_str(srctext)._l)
        html = b.decode('utf-8', 'replace')
        result['chapters'].append({'name': 'book.html', 'html': html})
        for m in nd:
            result['toc'].append({'name': unicode_str(m.get('name', '')), 'pos': m.get('pos', -1)})

    # 图片：VFS 中所有 Images 目录
    for d in (files.imgdir, files.k8images, files.hdimgdir):
        try:
            names = _host.vfsListdir(d)
        except Exception:
            names = []
        for nm in names:
            data = _host.vfsRead(d + '/' + nm)
            result['images'].append({'name': nm, 'data': list(data)})
    return result