# -*- coding: utf-8 -*-
# Python 标准库 shim：让 KindleUnpack(GPLv3) 源码在 Jint 中运行
# 本文件为桥接层原创代码；被加载的 KindleUnpack 源码保持原样、依 GPLv3 分发
import sys as _sys

PY2 = False
PY3 = True

# ---------- bytes / str ----------
class bytes(object):
    def __init__(self, v=None):
        if v is None:
            self._l = []
        elif isinstance(v, bytes):
            self._l = list(v._l)
        elif isinstance(v, str):
            self._l = [ord(c) & 0xFF for c in v]
        elif isinstance(v, int):
            self._l = [0] * v
        else:
            self._l = [int(x) & 0xFF for x in v]

    def __len__(self):
        return len(self._l)

    def __getitem__(self, k):
        if isinstance(k, slice):
            b = bytes()
            b._l = self._l[k]
            return b
        return self._l[k]

    def __setitem__(self, k, v):
        self._l[k] = v & 0xFF

    def __add__(self, o):
        b = bytes()
        b._l = self._l + list(o._l if isinstance(o, bytes) else o)
        return b

    def __radd__(self, o):
        b = bytes()
        b._l = list(o._l if isinstance(o, bytes) else o) + self._l
        return b

    def __mul__(self, n):
        b = bytes()
        b._l = self._l * n
        return b

    def __eq__(self, o):
        if isinstance(o, bytes):
            return self._l == o._l
        if isinstance(o, str):
            return self.decode('latin-1') == o
        return False

    def __ne__(self, o):
        return not self.__eq__(o)

    def __hash__(self):
        return hash(self.decode('latin-1'))

    def decode(self, enc='utf-8', errors='strict'):
        return _host.decodeBytes(self._l, enc, errors)

    def encode(self, enc='utf-8', errors='strict'):
        return self

    def find(self, sub, start=0, end=None):
        s = self.decode('latin-1')
        t = sub.decode('latin-1') if isinstance(sub, bytes) else sub
        return s.find(t, start, end if end is not None else len(s))

    def rfind(self, sub, start=0, end=None):
        s = self.decode('latin-1')
        t = sub.decode('latin-1') if isinstance(sub, bytes) else sub
        return s.rfind(t, start, end if end is not None else len(s))

    def index(self, sub, start=0, end=None):
        r = self.find(sub, start, end)
        if r < 0:
            raise ValueError('substring not found')
        return r

    def count(self, sub):
        return self.decode('latin-1').count(sub.decode('latin-1') if isinstance(sub, bytes) else sub)

    def startswith(self, p):
        p = p if isinstance(p, bytes) else bytes(p)
        return self._l[:len(p)] == p._l

    def endswith(self, p):
        p = p if isinstance(p, bytes) else bytes(p)
        if len(p) == 0:
            return True
        return self._l[-len(p):] == p._l

    def split(self, sep=None, maxsplit=-1):
        if sep is None:
            parts = self.decode('latin-1').split()
        else:
            t = sep.decode('latin-1') if isinstance(sep, bytes) else sep
            parts = self.decode('latin-1').split(t, maxsplit)
        return [bytes(p.encode('latin-1')) if False else bytes([ord(c) for c in p]) for p in parts]

    def rsplit(self, sep=None, maxsplit=-1):
        t = sep.decode('latin-1') if isinstance(sep, bytes) else sep
        parts = self.decode('latin-1').rsplit(t, maxsplit) if t else self.decode('latin-1').rsplit(None, maxsplit)
        return [bytes([ord(c) for c in p]) for p in parts]

    def join(self, it):
        out = []
        for x in it:
            if out:
                out += self._l
            out += list(x._l if isinstance(x, bytes) else x)
        b = bytes()
        b._l = out
        return b

    def strip(self, chars=None):
        return bytes(self.decode('latin-1').strip(chars.decode('latin-1') if isinstance(chars, bytes) else chars).encode('latin-1'))

    def lstrip(self, chars=None):
        return bytes(self.decode('latin-1').lstrip(chars.decode('latin-1') if isinstance(chars, bytes) else chars).encode('latin-1'))

    def rstrip(self, chars=None):
        return bytes(self.decode('latin-1').rstrip(chars.decode('latin-1') if isinstance(chars, bytes) else chars).encode('latin-1'))

    def replace(self, a, b, count=-1):
        sa = a.decode('latin-1') if isinstance(a, bytes) else a
        sb = b.decode('latin-1') if isinstance(b, bytes) else b
        return bytes(self.decode('latin-1').replace(sa, sb, count).encode('latin-1'))

    def upper(self):
        return bytes(self.decode('latin-1').upper().encode('latin-1'))

    def lower(self):
        return bytes(self.decode('latin-1').lower().encode('latin-1'))

    def hex(self):
        return ''.join('%02x' % x for x in self._l)

    def __repr__(self):
        return 'bytes(%d)' % len(self._l)


def bchr(i):
    return bytes([i])


def bord(c):
    if isinstance(c, int):
        return c
    if isinstance(c, bytes):
        return c[0]
    return ord(c)


def bstr(s):
    if isinstance(s, bytes):
        return s.decode('latin-1')
    return s


def binary_type():
    return bytes


def text_type():
    return str


def unicode_str(s, enc='utf-8'):
    if isinstance(s, bytes):
        return s.decode(enc, 'replace')
    return s


def utf8_str(s):
    if isinstance(s, bytes):
        return s
    return bytes(_host.encodeUtf8(s))


def hexlify(b):
    return bytes(b.hex().encode('latin-1'))


def lzip(*args):
    return list(zip(*args))


def unescapeit(s):
    return s


def add_cp65001_codec():
    pass


def unicode_argv():
    return []


# ---------- struct ----------
class _Struct(object):
    def __init__(self, fmt):
        self.fmt = fmt

    def unpack_from(self, buf, offset=0):
        return _host.structUnpack(self.fmt, buf._l if isinstance(buf, bytes) else list(buf), offset)

    def unpack(self, buf):
        return self.unpack_from(buf, 0)

    def pack(self, *vals):
        return bytes(_host.structPack(self.fmt, list(vals)))


class struct(object):
    Struct = _Struct

    @staticmethod
    def unpack_from(fmt, buf, offset=0):
        return _host.structUnpack(fmt, buf._l if isinstance(buf, bytes) else list(buf), offset)

    @staticmethod
    def unpack(fmt, buf):
        return struct.unpack_from(fmt, buf, 0)

    @staticmethod
    def pack(fmt, *vals):
        return bytes(_host.structPack(fmt, list(vals)))

    @staticmethod
    def calcsize(fmt):
        return _host.structCalcsize(fmt)


# ---------- re ----------
class _Match(object):
    def __init__(self, groups, gdict, s, e):
        self._g = groups
        self._gd = gdict
        self._s = s
        self._e = e

    def group(self, i=0):
        return self._g[i]

    def groups(self):
        return tuple(self._g[1:])

    def groupdict(self):
        return self._gd

    def start(self, i=0):
        return self._s

    def end(self, i=0):
        return self._e

    def span(self, i=0):
        return (self._s, self._e)


class re(object):
    I = 2
    IGNORECASE = 2
    M = 8
    MULTILINE = 8
    S = 16
    DOTALL = 16
    X = 64
    VERBOSE = 64
    U = 32
    UNICODE = 32

    @staticmethod
    def _prep(pat):
        if isinstance(pat, bytes):
            return pat.decode('latin-1')
        return pat

    @staticmethod
    def compile(pat, flags=0):
        return _Regex(re._prep(pat), flags)

    @staticmethod
    def search(pat, s, flags=0):
        return _Regex(re._prep(pat), flags).search(s)

    @staticmethod
    def match(pat, s, flags=0):
        return _Regex(re._prep(pat), flags).match(s)

    @staticmethod
    def fullmatch(pat, s, flags=0):
        return _Regex(re._prep(pat), flags).fullmatch(s)

    @staticmethod
    def findall(pat, s, flags=0):
        return _Regex(re._prep(pat), flags).findall(s)

    @staticmethod
    def finditer(pat, s, flags=0):
        return _Regex(re._prep(pat), flags).finditer(s)

    @staticmethod
    def sub(pat, repl, s, count=0, flags=0):
        return _Regex(re._prep(pat), flags).sub(repl, s, count)

    @staticmethod
    def subn(pat, repl, s, count=0, flags=0):
        return _Regex(re._prep(pat), flags).subn(repl, s, count)

    @staticmethod
    def split(pat, s, maxsplit=0, flags=0):
        return _Regex(re._prep(pat), flags).split(s, maxsplit)

    @staticmethod
    def escape(s):
        return _host.reEscape(s)


class _Regex(object):
    def __init__(self, pat, flags):
        self.pat = pat
        self.flags = flags

    def _s(self, s):
        return s.decode('latin-1') if isinstance(s, bytes) else s

    def _wrap(self, m):
        if m is None:
            return None
        return m

    def search(self, s):
        return _host.reSearch(self.pat, self._s(s), self.flags, False)

    def match(self, s):
        return _host.reSearch(self.pat, self._s(s), self.flags, True)

    def fullmatch(self, s):
        return _host.reFullmatch(self.pat, self._s(s), self.flags)

    def findall(self, s):
        return _host.reFindall(self.pat, self._s(s), self.flags)

    def finditer(self, s):
        return _host.reFinditer(self.pat, self._s(s), self.flags)

    def sub(self, repl, s, count=0):
        return _host.reSub(self.pat, self._s(s), repl, count, self.flags)

    def subn(self, repl, s, count=0):
        return _host.reSubn(self.pat, self._s(s), repl, count, self.flags)

    def split(self, s, maxsplit=0):
        return _host.reSplit(self.pat, self._s(s), maxsplit, self.flags)


# ---------- os / path ----------
class _path(object):
    @staticmethod
    def join(*parts):
        out = ''
        for p in parts:
            p = unicode_str(p)
            if not p:
                continue
            if not out:
                out = p
            elif out.endswith('/') or out.endswith('\\'):
                out += p
            else:
                out += '/' + p
        return out

    @staticmethod
    def split(p):
        p = unicode_str(p)
        i = max(p.rfind('/'), p.rfind('\\'))
        if i < 0:
            return ('', p)
        return (p[:i + 1], p[i + 1:])

    @staticmethod
    def basename(p):
        return _path.split(p)[1]

    @staticmethod
    def dirname(p):
        return _path.split(p)[0]

    @staticmethod
    def splitext(p):
        p = unicode_str(p)
        i = p.rfind('.')
        j = max(p.rfind('/'), p.rfind('\\'))
        if i > j + 1:
            return (p[:i], p[i:])
        return (p, '')

    @staticmethod
    def exists(p):
        return _host.vfsExists(unicode_str(p))

    @staticmethod
    def isfile(p):
        return _host.vfsExists(unicode_str(p))

    @staticmethod
    def isdir(p):
        return _host.vfsIsDir(unicode_str(p))


class os(object):
    path = _path
    sep = '/'
    linesep = '\n'
    name = 'posix'

    @staticmethod
    def fsencode(s):
        return utf8_str(s)

    @staticmethod
    def fsdecode(s):
        return unicode_str(s)

    @staticmethod
    def getcwd():
        return '/vfs'

    @staticmethod
    def getcwdu():
        return '/vfs'

    @staticmethod
    def mkdir(p):
        _host.vfsMkdir(unicode_str(p))

    @staticmethod
    def makedirs(p):
        _host.vfsMkdir(unicode_str(p))

    @staticmethod
    def listdir(p):
        return _host.vfsListdir(unicode_str(p))

    @staticmethod
    def walk(p):
        return _host.vfsWalk(unicode_str(p))

    @staticmethod
    def remove(p):
        _host.vfsRemove(unicode_str(p))

    @staticmethod
    def stat(p):
        return _host.vfsStat(unicode_str(p))


# ---------- io / open ----------
class _File(object):
    def __init__(self, path, mode):
        self.path = unicode_str(path)
        self.mode = mode
        self._buf = []
        self._pos = 0
        if 'r' in mode:
            data = _host.vfsRead(self.path)
            self._buf = list(data)
        self.closed = False

    def read(self, n=-1):
        if n is None or n < 0:
            chunk = self._buf[self._pos:]
            self._pos = len(self._buf)
        else:
            chunk = self._buf[self._pos:self._pos + n]
            self._pos += len(chunk)
        b = bytes()
        b._l = chunk
        if 'b' in self.mode:
            return b
        return b.decode('utf-8', 'replace')

    def write(self, data):
        if isinstance(data, str):
            data = utf8_str(data)
        self._buf += list(data._l)
        return len(data)

    def seek(self, pos, whence=0):
        if whence == 0:
            self._pos = pos
        elif whence == 1:
            self._pos += pos
        else:
            self._pos = len(self._buf) + pos

    def tell(self):
        return self._pos

    def flush(self):
        pass

    def close(self):
        if not self.closed and ('w' in self.mode or 'a' in self.mode):
            _host.vfsWrite(self.path, self._buf)
        self.closed = True

    def __enter__(self):
        return self

    def __exit__(self, *a):
        self.close()
        return False


def open(path, mode='r'):
    return _File(path, mode)


# ---------- 其他标准库 ----------
class binascii(object):
    @staticmethod
    def hexlify(b):
        return hexlify(b)

    @staticmethod
    def unhexlify(s):
        s = unicode_str(s)
        return bytes([int(s[i:i + 2], 16) for i in range(0, len(s), 2)])


class codecs(object):
    @staticmethod
    def lookup(name):
        return None

    @staticmethod
    def register(fn):
        pass


class uuid(object):
    @staticmethod
    def uuid4():
        return _host.newUuid()


class datetime(object):
    @staticmethod
    def utcnow():
        return _Dt()

    @staticmethod
    def now():
        return _Dt()


class _Dt(object):
    def strftime(self, fmt):
        return _host.utcNowStr(fmt)


class itertools(object):
    @staticmethod
    def cycle(it):
        return _Cycle(it)


class _Cycle(object):
    def __init__(self, it):
        self._l = list(it)
        self._i = 0

    def __iter__(self):
        return self

    def __next__(self):
        if not self._l:
            raise StopIteration()
        v = self._l[self._i % len(self._l)]
        self._i += 1
        return v

    next = __next__


class zlib(object):
    @staticmethod
    def decompress(data):
        return bytes(_host.zlibDecompress(list(data._l)))


class array(object):
    def __init__(self, typecode, init=None):
        self._l = list(init) if init is not None else []

    def append(self, v):
        self._l.append(v)

    def extend(self, it):
        self._l += list(it)

    def __len__(self):
        return len(self._l)

    def __getitem__(self, k):
        return self._l[k]

    def __iter__(self):
        return iter(self._l)

    def tobytes(self):
        return bytes(self._l)


class traceback(object):
    @staticmethod
    def format_exc():
        return _host.lastError()


class getopt(object):
    class GetoptError(Exception):
        pass

    @staticmethod
    def getopt(args, short, long=None):
        return ([], list(args))


class sys(object):
    version = '3.8.0'
    version_info = (3, 8, 0)
    platform = 'win32'
    maxunicode = 1114111
    argv = []

    @staticmethod
    def getfilesystemencoding():
        return 'utf-8'

    @staticmethod
    def getdefaultencoding():
        return 'utf-8'

    stdout = _StdOut()
    stderr = _StdOut()


class _StdOut(object):
    def write(self, s):
        _host.log(unicode_str(s))

    def flush(self):
        pass


class html(object):
    class parser(object):
        class HTMLParser(object):
            def unescape(self, s):
                return _host.htmlUnescape(s)


class urllib(object):
    class parse(object):
        @staticmethod
        def unquote(s):
            return _host.urlUnquote(s)


def print(*args, **kw):
    _host.log(' '.join(unicode_str(a) for a in args))