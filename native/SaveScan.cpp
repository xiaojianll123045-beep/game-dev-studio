#include <cstdint>
#include <cstring>
#include <emmintrin.h>
namespace {
using B = uint8_t;
enum Phase : B { Object, Key, Colon, Value, ObjectEnd, Array, Element, ArrayEnd };
inline bool digit(B c) { return unsigned(c-48)<10; }
// Parse a single token atomically. A partial token remains in the caller buffer.
int quoted(const B* s,int n,int i) {
    while(i<n) {
        // Only skip printable ASCII. Signed compare also stops at every UTF-8 lead byte.
        while(n-i>=16) {
            const auto v=_mm_loadu_si128(reinterpret_cast<const __m128i*>(s+i));
            const auto delim=_mm_or_si128(_mm_cmpeq_epi8(v,_mm_set1_epi8(34)),_mm_cmpeq_epi8(v,_mm_set1_epi8(92)));
            const unsigned mask=_mm_movemask_epi8(_mm_or_si128(delim,_mm_cmplt_epi8(v,_mm_set1_epi8(32))));
            if(mask) { i+=__builtin_ctz(mask); break; }
            i+=16;
        }
        if(i==n) return 0;
        unsigned c=s[i++];
        if(c==34) return i;
        if(c<32) return -1;
        if(c==92) {
            if(i==n) return 0;
            c=s[i++];
            if(c==117) {
                if(n-i<4) return 0;
                for(int k=0;k<4;++k) { unsigned h=s[i++]; if(!digit(h) && (h|32u)-97u>=6) return -1; }
            } else if(c!=34 && c!=92 && c!=47 && c!=98 && c!=102 && c!=110 && c!=114 && c!=116) return -1;
        } else if(c>=128) {
            if(c<194 || c>244) return -1;
            int more=c<224?1:c<240?2:3;
            if(n-i<more) return 0;
            if((c==224 && s[i]<160)||(c==237 && s[i]>=160)||(c==240 && s[i]<144)||(c==244 && s[i]>=144)) return -1;
            while(more--) if((s[i++]&192)!=128) return -1;
        }
    }
    return 0;
}
int scalar(const B* s,int n,int i) {
    B c=s[i];
    if(c==34) return quoted(s,n,i+1);
    if(c==116 || c==102 || c==110) {
        int len=c==102?5:4;
        if(n-i<len) return 0;
        return std::memcmp(s+i,c==116?"true":c==102?"false":"null",len)==0 ? i+len : -1;
    }
    if(c==45 && ++i==n) return 0;
    if(!digit(s[i])) return -1;
    if(s[i++]!=48) while(i<n && digit(s[i])) ++i;
    if(i<n && s[i]==46) {
        if(++i==n) return 0;
        if(!digit(s[i])) return -1;
        while(i<n && digit(s[i])) ++i;
    }
    if(i<n && (s[i]|32)==101) {
        if(++i==n) return 0;
        if((s[i]==43 || s[i]==45) && ++i==n) return 0;
        if(!digit(s[i])) return -1;
        while(i<n && digit(s[i])) ++i;
    }
    return i==n?0:i;
}
}
// Stack contains only phases; no pointer survives a refill. The opener is already consumed.
extern "C" __declspec(dllexport) int dm_save_scan_v1(const B* s,int n,B* stack,int limit,int* level) noexcept {
    if(!s || !stack || !level || n<0 || limit<1 || limit>64 || *level<1 || *level>limit) return -1;
    int d=*level,i=0;
    while(i<n) {
        B c=s[i];
        if(c==32 || c==9 || c==10 || c==13) { ++i; continue; }
        B& phase=stack[d-1];
        if((c==125 && (phase==Object || phase==ObjectEnd)) || (c==93 && (phase==Array || phase==ArrayEnd))) {
            ++i; if(--d==0) break; continue;
        }
        if(phase==ObjectEnd || phase==ArrayEnd) {
            if(c!=44) return -1;
            phase=phase==ObjectEnd?Key:Element; ++i; continue;
        }
        if(phase==Colon) { if(c!=58) return -1; phase=Value; ++i; continue; }
        if(phase==Object || phase==Key) {
            if(c!=34) return -1;
            int next=quoted(s,n,i+1); if(next<0) return -1; if(!next) break;
            i=next;
            if(i<n && s[i]==58) { ++i; phase=Value; }
            else phase=Colon;
            continue;
        }
        if(phase!=Value && phase!=Array && phase!=Element) return -1;
        B after=phase==Value?ObjectEnd:ArrayEnd;
        if(c==123 || c==91) {
            if(d==limit) return -1;
            phase=after; stack[d++]=c==123?Object:Array; ++i; continue;
        }
        int next=scalar(s,n,i); if(next<0) return -1; if(!next) break;
        i=next; phase=after;
        if(i<n && s[i]==44) { ++i; phase=after==ObjectEnd?Key:Element; }
    }
    *level=d; return i;
}
