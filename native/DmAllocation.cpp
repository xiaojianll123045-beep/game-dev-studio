#include <cmath>
#include <numeric>
#include <cstdint>
#include <cstring>
#include <vector>
// Canonical profiles share a byte arena. Hash matches always require a full byte comparison.
extern "C" __declspec(dllexport) int dm_profiles_v1(const uint8_t* bytes,int length,const int* offsets,int n,int* ids) noexcept {
    if(!bytes || !offsets || !ids || length<0 || n<1 || offsets[0]!=0 || offsets[n]!=length) return -1;
    try {
        size_t capacity=2; while(capacity<size_t(n)*2) capacity*=2;
        std::vector<int> table(capacity,-1);
        int groups=0;
        for(int i=0;i<n;++i) {
            int begin=offsets[i], end=offsets[i+1];
            if(end<=begin || end>length) return -1;
            uint64_t h=uint64_t(end-begin);
            int j=begin;
            for(;end-j>=8;j+=8) {
                uint64_t value; std::memcpy(&value,bytes+j,8);
                h=(h^value)*0x9e3779b97f4a7c15ULL; h^=h>>31;
            }
            for(;j<end;++j) h=(h^bytes[j])*1099511628211ULL;
            size_t slot=(h^(h>>32))&(capacity-1);
            for(;;slot=(slot+1)&(capacity-1)) {
                int k=table[slot];
                if(k<0) { table[slot]=i; ids[i]=groups++; break; }
                if(offsets[k+1]-offsets[k]==end-begin && !std::memcmp(bytes+begin,bytes+offsets[k],end-begin)) {
                    ids[i]=ids[k]; break;
                }
            }
        }
        return groups;
    } catch(...) { return -1; }
}

namespace {
struct Stream {
    uint64_t state;
    uint64_t word() noexcept {
        uint64_t x = state += 0x9e3779b97f4a7c15ULL;
        x = (x ^ (x >> 30)) * 0xbf58476d1ce4e5b9ULL;
        x = (x ^ (x >> 27)) * 0x94d049bb133111ebULL;
        return x ^ (x >> 31);
    }
    double unit() noexcept { return (word() >> 11) * 0x1p-53; }
    double gamma(double shape) noexcept {
        const double d = shape - 1.0 / 3, c = 1 / std::sqrt(9 * d);
        for (;;) {
            const double radius = std::sqrt(-2 * std::log(1 - unit()));
            const double normal = radius * std::cos(6.283185307179586 * unit());
            const double z = 1 + c * normal;
            if (z <= 0) continue;
            const double cube = z * z * z, u = 1 - unit(), square = normal * normal;
            if (u < 1 - 0.0331 * square * square || std::log(u) < 0.5 * square + d * (1 - cube + std::log(cube)))
                return d * cube;
        }
    }
    int64_t sample(int64_t n, double p) noexcept {
        // Invariant: result = base + sign * Binomial(n,p) for the remaining stream.
        int64_t base = 0, sign = 1;
        for (;;) {
            if (n <= 0 || p <= 0) return base;
            if (p >= 1) return base + sign*n;
            if (p > 0.5) { base += sign*n; sign = -sign; p = 1-p; continue; }
            if (n * p < 24) {
                const double rate = -std::log1p(-p);
                int64_t successes = 0;
                while (n > 0) {
                    double skip = std::floor(-std::log(1 - unit()) / rate);
                    if (skip >= n) break;
                    n -= static_cast<int64_t>(skip) + 1;
                    ++successes;
                }
                return base + sign*successes;
            }
            const int64_t k = n / 2 + 1;
            const double left = gamma(k);
            const double right = gamma(n - k + 1);
            const double x = left / (left + right);
            if (x > p) { n=k-1; p/=x; }
            else { base+=sign*k; n-=k; p=(p-x)/(1-x); }
        }
    }
};
}
#include <algorithm>
#include <charconv>
struct Choice {
    double weight, suffix; uint64_t seed; int64_t take;
    int32_t offset, length, kind, index;
};
static_assert(sizeof(Choice) == 48);
namespace {
struct ChoiceHash {
    uint64_t h;
    void byte(unsigned c) { h=(h^c)*1099511628211ULL; }
    void header(uint64_t size) {
        char digits[20]; auto end=std::to_chars(digits,digits+20,size).ptr;
        for(auto p=digits;p!=end;++p) byte(*p);
        byte(58);
    }
    static uint64_t frame(unsigned n) {
        uint64_t size=uint64_t(n)+2; while(n>=10) { n/=10; ++size; } return size;
    }
    // Frame lengths and ordinal ordering use UTF-16. The replay hash consumes UTF-8.
    void text(const uint16_t* s, int n) {
        for(int i=0;i<n;++i) {
            unsigned c=s[i];
            if(c<128) { byte(c); continue; }
            if(c>=0xd800 && c<=0xdfff) {
                if(c<=0xdbff && i+1<n && s[i+1]>=0xdc00 && s[i+1]<=0xdfff)
                    c=0x10000+((c-0xd800)<<10)+(s[++i]-0xdc00);
                else c=0xfffd;
            }
            if(c>=0x10000) { byte(0xf0|(c>>18)); byte(0x80|((c>>12)&63)); }
            else if(c>=0x800) byte(0xe0|(c>>12));
            else byte(0xc0|(c>>6));
            if(c>=0x800) byte(0x80|((c>>6)&63));
            byte(0x80|(c&63));
        }
    }
};
}
struct Observation {
    uint64_t reach, awareness, consider, position, domain;
    double reachChance, noticeChance, fit, value, fatigue, trust;
    int64_t reached, aware, considered, start;
};
static_assert(sizeof(Observation)==120);
extern "C" __declspec(dllexport) int dm_observe_v1(Observation* r, int64_t count, const uint16_t* scope, int len) noexcept {
    if(!r || count<0 || !scope || len<0) return 0;
    auto stream=[&](uint64_t prefix) {
        ChoiceHash h{prefix}; h.header(ChoiceHash::frame(len)); h.header(len); h.text(scope,len);
        uint64_t x=h.h^r->domain;
        x=(x^(x>>30))*0xbf58476d1ce4e5b9ULL;
        x=(x^(x>>27))*0x94d049bb133111ebULL;
        return Stream{x^(x>>31)};
    };
    r->reached=stream(r->reach).sample(count,r->reachChance);
    r->aware=r->reached ? stream(r->awareness).sample(r->reached,r->noticeChance) : 0;
    double p=(0.1+0.45*r->fit+0.45*r->value)*(1-0.65*r->fatigue)*std::clamp(r->trust,0.3,1.4);
    r->considered=r->aware && p>0 ? stream(r->consider).sample(r->aware,std::min(1.0,p)) : 0;
    r->start=0;
    if(r->reached && count>1) {
        auto rng=stream(r->position);
        uint64_t n=count, threshold=(0ULL-n)%n, x;
        do { x=rng.word(); } while(x<threshold);
        r->start=x%n;
    }
    return 1;
}
extern "C" __declspec(dllexport) int dm_observe_grid_v1(Observation* r, int64_t count, const uint16_t* scope, int len) noexcept {
    if(count<=16) return dm_observe_v1(r,count,scope,len);
    constexpr int64_t groups=16;
    if(!dm_observe_v1(r,groups,scope,len)) return 0;
    const int64_t start=r->start;
    auto boundary=[count](int64_t pos) { return (__int128(count)*pos)/16; };
    auto width=[&](int64_t units) { return int64_t(boundary(start+units)-boundary(start)); };
    r->reached=width(r->reached); r->aware=width(r->aware); r->considered=width(r->considered);
    r->start=int64_t(boundary(start));
    return 1;
}
extern "C" __declspec(dllexport) int dm_observe_fuzzy_v1(Observation* r, int64_t count, const uint16_t* scope, int len) noexcept {
    if(count<=2) return dm_observe_v1(r,count,scope,len);
    constexpr int64_t groups=2;
    if(!dm_observe_v1(r,groups,scope,len)) return 0;
    const int64_t start=r->start;
    auto boundary=[count](int64_t pos) { return (__int128(count)*pos)/groups; };
    auto width=[&](int64_t units) { return int64_t(boundary(start+units)-boundary(start)); };
    r->reached=width(r->reached); r->aware=width(r->aware); r->considered=width(r->considered);
    r->start=int64_t(boundary(start));
    return 1;
}
extern "C" __declspec(dllexport) double dm_tendency_v1(double quality,double fit,double pull,double fatigue,double price,double time,double trust) noexcept {
    // Budget share makes small price differences irrelevant when the buyer has ample funds.
    const double cost=price<=.05 ? 1 : price<=.12 ? .9 : price<=.25 ? .72 : price<=.5 ? .5 : price<=.8 ? .28 : .14;
    const double appeal=quality>=.85 ? 3.5 : quality>=.65 ? 2.2 : quality>=.45 ? 1.45 : quality>=.25 ? .92 : .55;
    const double preference=fit>=.7 ? 1.45 : fit>=.4 ? 1 : .63;
    const double interest=pull>=.65 ? 4 : pull>=.3 ? 2.2 : pull>0 ? 1.25 : 1;
    return trust*cost*appeal*preference*interest*(fatigue>.65 ? .32 : fatigue>.25 ? .55 : 1)*(time>.6 ? .5 : time>.2 ? .75 : 1)*.65;
}
// Stable score bands, with independent company/month draws for near ties.
extern "C" __declspec(dllexport) int dm_research_v1(uint64_t seed,double* scores,int count) noexcept {
    if(!scores || count<1) return 0;
    Stream stream{seed};
    for(int i=0;i<count;++i) {
        double score=scores[i];
        if(!std::isfinite(score)) return 0;
        int exponent=0; double fraction=std::frexp(score,&exponent);
        if(score==0) { scores[i]=0; continue; }
        double band=std::floor(fraction*8);
        double bias=stream.unit();
        double rank=std::ldexp((band+bias)/8,exponent);
        scores[i]=std::isfinite(rank) ? rank : score;
    }
    return 1;
}
// Sorted input IDs define the replay order. Keep only the best distinct directions plus one fallback.
extern "C" __declspec(dllexport) int dm_projects_v1(uint64_t seed,double* scores,int* meta,int count,int* top,int cap) noexcept {
    if(!meta || !top || cap<1 || cap>count || !scores) return -1;
    Stream stream{seed};
    for(int i=0;i<count;++i) {
        const double score=scores[i];
        if(!std::isfinite(score)) return -1;
        int exponent=0; double fraction=std::frexp(score,&exponent);
        if(score==0) { scores[i]=0; continue; }
        double band=std::floor(fraction*8);
        double bias=stream.unit();
        double rank=std::ldexp((band+bias)/8,exponent);
        if(!(meta[i]&2)) scores[i]=std::isfinite(rank) ? rank : score;
    }
    int used=0;
    auto ahead=[&](int i,int j) {
        if((meta[i]&2)!=(meta[j]&2)) return (meta[i]&2)>(meta[j]&2);
        if(scores[i]!=scores[j]) return scores[i]>scores[j];
        return (meta[i]&1)>(meta[j]&1);
    };
    for(int i=0;i<count;++i) {
        int pos=0; while(pos<used && !ahead(i,top[pos])) ++pos;
        if(pos==cap) continue;
        int dup=0; while(dup<used && (meta[top[dup]]>>2)!=(meta[i]>>2)) ++dup;
        if(dup<pos) continue;
        if(dup==used && used<cap) ++used;
        for(int j=std::min(dup,cap-1);j>pos;--j) top[j]=top[j-1];
        top[pos]=i;
    }
    return used;
}
extern "C" __declspec(dllexport) int dm_pool_v1(uint64_t seed,int n,int skip,int* picks,int limit) noexcept {
    if(n<1 || skip<0 || skip>=n || !picks || limit<0) return -1;
    Stream rng{seed}; int size=std::min(n-1,limit);
    if(!size) return 0;
    int64_t pos=rng.word()%(n-1);
    int step=1+rng.word()%(n-1);
    while(std::gcd(step,n-1)!=1) --step;
    for(int i=0;i<size;++i) { picks[i]=int(pos)+(pos>=skip); pos=(pos+step)%(n-1); }
    return size;
}
extern "C" __declspec(dllexport) int64_t dm_history_v1(int64_t n, int64_t owners, int64_t draws, uint64_t seed, const uint16_t* name, int length) noexcept {
    if(n<0 || owners<0 || owners>n || draws<0 || draws>n || !name || length<0) return -1;
    int64_t base=0, sign=1;
    if(draws>n-draws) { base=owners; sign=-1; draws=n-draws; }
    if(owners>n-owners) { base+=sign*draws; sign=-sign; owners=n-owners; }
    if(owners<draws) std::swap(owners,draws);
    if(!draws) return base;
    ChoiceHash key{14695981039346656037ULL}; key.text(name,length);
    auto mix=[](uint64_t x){
        x=(x^(x>>30))*0xbf58476d1ce4e5b9ULL;
        x=(x^(x>>27))*0x94d049bb133111ebULL;
        return x^(x>>31);
    };
    uint64_t state=mix(key.h^seed);
    while(draws>0 && owners>0) {
        if(owners==n) return base+sign*draws;
        const uint64_t bound=n, threshold=(0ULL-bound)%bound;
        uint64_t word;
        do { word=mix(state+=0x9e3779b97f4a7c15ULL); } while(word<threshold);
        if(word%bound<uint64_t(owners)) { base+=sign; --owners; }
        --n; --draws;
    }
    return base;
}
static int allocateChoices(Choice* rows, int size, int64_t count,
    const uint16_t* ids, int chars, uint64_t prefix, uint64_t domain, int64_t start, int range) noexcept {
    if(!rows || !ids || size<1 || count<0 || chars<0 || start<0) return 0;
    for(int i=0;i<size;++i) {
        const auto& a=rows[i];
        if(a.offset<0 || a.length<0 || a.offset>chars-a.length || !(a.weight>0)) return 0;
    }
    std::sort(rows, rows+size, [ids](const Choice& a,const Choice& b) {
        if(a.kind!=b.kind) return a.kind<b.kind;
        int common=std::min(a.length,b.length);
        for(int i=0;i<common;++i) if(ids[a.offset+i]!=ids[b.offset+i]) return ids[a.offset+i]<ids[b.offset+i];
        return a.length!=b.length ? a.length<b.length : a.index<b.index;
    });
    double sum = 0;
    for (int i = size; i-- > 0;) {
        if (!(rows[i].weight > 0)) return 0;
        rows[i].suffix = sum = rows[i].weight + sum;
    }
    if (!std::isfinite(sum)) return 0;
    if(range) {
        // One random offset per eligible interval, with a bounded number of draws.
        Stream rng{prefix ^ domain ^ (uint64_t(start)*0x9e3779b97f4a7c15ULL) ^ 0x72616e676531ULL};
        const int groups=int(std::min<int64_t>(range,count));
        for(int i=0;i<size;++i) rows[i].take=0;
        if(!groups) return 1;
        const double offset=rng.unit();
        const int extra=int(count%groups), rotate=int(rng.unit()*groups);
        int i=0; double edge=rows[0].weight;
        for(int j=0;j<groups;++j) {
            const double ticket=((j+offset)/groups)*sum;
            while(i+1<size && ticket>=edge) edge+=rows[++i].weight;
            rows[i].take+=count/groups+((j+rotate)%groups<extra);
        }
        return 1;
    }
    char digits[20]; auto end=std::to_chars(digits,digits+20,start).ptr;
    unsigned length=unsigned(end-digits);
    for(int i=0;i<size-1;++i) {
        Choice& item=rows[i];
        ChoiceHash key{prefix};
        key.header(ChoiceHash::frame(length)+ChoiceHash::frame(item.length));
        key.header(length);
        for(auto p=digits;p!=end;++p) key.byte(*p);
        key.header(item.length); key.text(ids+item.offset,item.length);
        uint64_t x=key.h^domain;
        x=(x^(x>>30))*0xbf58476d1ce4e5b9ULL;
        x=(x^(x>>27))*0x94d049bb133111ebULL;
        item.seed=x^(x>>31);
        item.take=Stream{item.seed}.sample(count,item.weight/item.suffix);
        count-=item.take;
    }
    rows[size-1].take=count;
    return 1;
}
extern "C" __declspec(dllexport) int dm_allocate_v2(Choice* rows, int size, int64_t count,
    const uint16_t* ids, int chars, uint64_t prefix, uint64_t domain, int64_t start) noexcept {
    return allocateChoices(rows,size,count,ids,chars,prefix,domain,start,false);
}
extern "C" __declspec(dllexport) int dm_range_v1(Choice* rows, int size, int64_t count,
    const uint16_t* ids, int chars, uint64_t prefix, uint64_t domain, int64_t start) noexcept {
    return allocateChoices(rows,size,count,ids,chars,prefix,domain,start,64);
}
extern "C" __declspec(dllexport) int dm_fuzzy_v1(Choice* rows, int size, int64_t count,
    const uint16_t* ids, int chars, uint64_t prefix, uint64_t domain, int64_t start) noexcept {
    return allocateChoices(rows,size,count,ids,chars,prefix,domain,start,2);
}
extern "C" __declspec(dllexport) int dm_single_draw_v1(Choice* rows, int size, int64_t count,
    const uint16_t* ids, int chars, uint64_t prefix, uint64_t domain, int64_t start) noexcept {
    return allocateChoices(rows,size,count,ids,chars,prefix,domain,start,1);
}

struct Slice { int64_t count, offset, remaining; int32_t member, action; };
static_assert(sizeof(Slice) == 32);
// Merge two ordered partitions without allocating or reordering any households.
extern "C" __declspec(dllexport) int dm_slices_v3(const int64_t* sizes, int members, int actions, Slice* out, int capacity) noexcept {
    if (!sizes || !out || members <= 0 || actions <= 0 || members > INT32_MAX - actions) return -1;
    int i = 0, j = members, used = 0;
    int64_t a = sizes[i], b = sizes[j];
    while (true) {
        if (a <= 0 || b <= 0 || used >= capacity) return -1;
        const int64_t take = a < b ? a : b;
        out[used++] = {take, sizes[i] - a, a - take, i, j - members};
        a -= take; b -= take;
        if (!a && ++i < members) a = sizes[i];
        if (!b && ++j < members + actions) b = sizes[j];
        if (i == members || j == members + actions)
            return i == members && j == members + actions ? used : -1;
    }
}

#include <algorithm>
struct Arc { int64_t start, considered, saving; };
struct Edge { int64_t position; uint64_t mask; };
static_assert(sizeof(Arc)==24 && sizeof(Edge)==16);
// Toggle all changes at a tied boundary together. Bit order is candidate order.
extern "C" __declspec(dllexport) int dm_sweep_v1(const Arc* rows, int n, int64_t total, Edge* edges, int capacity) noexcept {
    if (!rows || !edges || total <= 0 || n < 1 || n > 64 || capacity < 4*n+2) return -1;
    int size = 0;
    uint64_t active = 0;
    edges[size++] = {0,0};
    edges[size++] = {total,0};
    for (int i=0; i<n; ++i) {
        const auto row = rows[i];
        if (row.start < 0 || row.start >= total || row.considered < 0 || row.considered > total || row.saving < 0 || row.saving > total) return -1;
        const auto tail = total - row.start;
        const auto bit = uint64_t{1} << i;
        if (row.considered == total || row.considered >= tail) active |= bit;
        auto add = [&](int64_t length, uint64_t change) {
            if (length == 0 || length == total) return;
            edges[size++] = {row.start, change};
            edges[size++] = {length < tail ? row.start + length : length - tail, change};
        };
        add(row.considered, bit);
        add(row.saving, 0);
    }
    std::sort(edges, edges+size, [](Edge a, Edge b){return a.position < b.position;});
    int used = 0;
    for (int j=0; j<size;) {
        const auto at = edges[j].position;
        do { active ^= edges[j++].mask; } while (j<size && edges[j].position == at);
        edges[used++] = {at,active};
    }
    return used;
}

// Large groups use a linear delta stream. Each edge stores the exclusive delta end.
extern "C" __declspec(dllexport) int dm_wide_v1(const Arc* rows, int n, int64_t total, Edge* edges, int capacity,
    uint64_t* words, int wordCount, int32_t* changes, int changeCount) noexcept {
    if (!rows || !edges || !words || !changes || total<=0 || n<=64 || n>(INT32_MAX-2)/4 ||
        capacity < 4*n+2 || changeCount < 2*n || wordCount < (n+63)/64) return -1;
    std::fill_n(words, (n+63)/64, uint64_t{0});
    int size = 0;
    edges[size++] = {0,0};
    edges[size++] = {total,0};
    for (int i=0; i<n; ++i) {
        const auto row = rows[i];
        if (row.start < 0 || row.start >= total || row.considered < 0 || row.considered > total || row.saving < 0 || row.saving > total) return -1;
        const auto tail = total - row.start;
        if (row.considered >= tail) words[i/64] |= uint64_t{1} << (i%64);
        auto add = [&](int64_t length, uint64_t change) {
            if (length == 0 || length == total) return;
            edges[size++] = {row.start, change};
            edges[size++] = {length < tail ? row.start + length : length - tail, change};
        };
        add(row.considered, uint64_t(i+1));
        add(row.saving, 0);
    }
    std::sort(edges, edges+size, [](Edge a, Edge b){return a.position < b.position;});
    int used=0, count=0;
    for (int j=0; j<size;) {
        const auto at=edges[j].position;
        do {
            const auto id=edges[j++].mask;
            if (id) changes[count++]=int32_t(id-1);
        } while (j<size && edges[j].position==at);
        edges[used++]={at,uint64_t(count)};
    }
    return used;
}

#include <cstring>
// One signed count followed by thirteen signed minor-unit amounts per row.
extern "C" __declspec(dllexport) int dm_ledger_v1(const int64_t* rows, int n, int64_t* result) noexcept {
    if (!rows || !result || n<0 || n>256) return -1;
    int64_t count=result[0];
    __int128 sums[13];
    std::memcpy(sums,result+1,sizeof sums);
    for (int i=0; i<n; ++i,rows+=14) {
        if (__builtin_add_overflow(count,rows[0],&count)) return 0;
        for (int k=0;k<13;++k) {
            const auto amount=rows[k+1];
            if (amount && __builtin_add_overflow(sums[k],__int128(amount)*rows[0],&sums[k])) return 0;
        }
    }
    result[0]=count;
    std::memcpy(result+1,sums,sizeof sums);
    return 1;
}

extern "C" __declspec(dllexport) int dm_households_v1(const int64_t* sizes, int n, int64_t first, int64_t rest, int64_t* offset) noexcept {
    if (!sizes || !offset || n<=0 || first<=0 || rest<=0) return -1;
    int split=-1;
    for(int i=0;i<n;++i) {
        const auto size=sizes[i];
        if(size<=0) return -1;
        if(first>size) { first-=size; continue; }
        if(split<0) { split=i; *offset=first; }
        if(size-first>rest) return -1;
        rest-=size-first; first=0;
    }
    return rest==0 && first==0 ? split : -1;
}

struct Threat { double share, last, same, other; };
extern "C" __declspec(dllexport) int dm_threat_v1(Threat* rows, int n, double weight, double growth) noexcept {
    if (!rows || n < 0) return 0;
    for(int i=0; i<n; ++i) {
        auto& row=rows[i];
        double value=weight*row.share+growth*std::max(0.0,row.share-row.last);
        row.same=std::clamp(value,0.0,1.0);
        row.other=std::clamp(value*0.5,0.0,1.0);
    }
    return 1;
}

struct Partner { double priority, share; int32_t id, index; };
static_assert(sizeof(Partner)==24);
extern "C" __declspec(dllexport) int dm_rank_v1(Partner* rows,int n,int limit) noexcept {
    if(!rows || n<0 || limit<0) return -1;
    const int k=std::min(n,limit);
    if(!k) return 0;
    std::partial_sort(rows,rows+k,rows+n,[](const Partner& a,const Partner& b){
        if (a.priority!=b.priority && !(std::isnan(a.priority)&&std::isnan(b.priority)))
            return a.priority>b.priority || std::isnan(b.priority);
        if (a.share!=b.share && !(std::isnan(a.share)&&std::isnan(b.share)))
            return a.share>b.share || std::isnan(b.share);
        return a.id==b.id ? a.index<b.index : a.id<b.id;
    });
    return k;
}
