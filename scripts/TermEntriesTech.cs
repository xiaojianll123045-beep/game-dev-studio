internal static partial class TermEntries
{
    static partial void AddTech(Define add)
    {
        // Operating systems and driver support
        add("操作系统", "Operating system", "管理硬件并为软件提供接口。内核先占用一部分算力和内存，余下资源才供游戏使用。", "Manages hardware and provides software interfaces. Games share the CPU and RAM left after the kernel loads.", "", "OS|Operating systems");
        add("系统内核", "Kernel", "负责调度任务和分配内存。启用更多常驻功能会挤占游戏资源。", "Schedules tasks and assigns memory. Resident features leave less room for games.", "内核", "");
        add("裸机监控程序", "Bare-metal monitor", "程序直接控制硬件，开销小，但一个模块卡死可能拖垮整机。", "Programs control hardware directly. Overhead is low, but one stalled module can freeze the device.");
        add("标准均衡内核", "Balanced kernel", "内核把处理时间分给不同任务，便于输入和音频及时响应。", "Divides processor time between tasks to keep input and audio responsive.");
        add("全功能内核", "Full-service kernel", "为商店、语音和云服务预留资源。需要抢占式调度和统一驱动接口。", "Reserves resources for store, voice and cloud services. Requires preemption and a common driver interface.", "全功能生态底座", "");
        add("时钟中断", "Timer interrupt", "硬件定时通知内核。游戏中这是协作式调度的硬件条件，抢占式内核还可借它切换任务。", "A periodic hardware signal required for cooperative scheduling here. A preemptive kernel can use it to switch tasks.", "", "Timer");
        add("协作式调度", "Cooperative scheduling", "程序主动让出处理器。某个程序运行太久，其他任务就得等。", "Programs give up the CPU voluntarily. A long task can hold up everything else.");
        add("抢占式多任务", "Preemptive multitasking", "内核可中断当前任务，让其他程序继续运行。向设备厂商和开源社区发行时需要它。", "The kernel can interrupt a task to run another. OEM and open-source releases require this feature.", "抢占式内核|抢占式调度", "Preemption");
        add("直接内存访问", "Direct memory access", "设备可自行搬运数据，后台读取时处理器仍能工作。抢占式多任务要求硬件支持此功能。", "Devices transfer data while the CPU keeps working. Preemptive multitasking requires this hardware support.", "", "DMA");
        add("内存管理单元", "Memory management unit", "把程序地址映射到物理内存，隔离不同进程。研究分页需要它。", "Maps program addresses to physical memory and separates processes. Required for paging.", "", "MMU");
        add("虚拟内存分页", "Virtual memory paging", "内存不足时把部分数据暂存到外部存储。介质越慢，换页等待越久。", "Moves pages to storage when RAM runs short. Slower media mean longer waits when those pages return.", "虚拟内存|换页", "Virtual memory");
        add("64 位寻址", "64-bit addressing", "Wide 扩大单个进程能访问的空间，可装入更大的素材。更改寻址方式后要重新认证驱动。", "Wide lets a process address larger assets. Changing address width requires driver recertification.", "64 位地址空间|64位寻址", "Wide|64-bit address space");
        add("硬件抽象层", "Hardware abstraction layer", "用统一接口隐藏设备差异，换芯时能复用驱动，缩短移植工期。", "A common interface lets drivers work across different chips, shortening ports to new devices.", "", "HAL");
        add("统一图形 API", "Unified graphics API", "让程序用同一套接口绘图。切换接口后，已有预装机型需重新认证。", "Gives programs a common rendering interface. Switching it requires recertifying existing OEM models.", "图形接口|图形 API", "Graphics API");
        add("对称多处理", "Symmetric multiprocessing", "调度器把可并行的任务分给空闲核心。硬件必须保持各核心缓存一致。", "Schedules parallel work on free cores. The hardware must keep their caches consistent.", "", "SMP");
        add("多核缓存一致性", "Coherent multicore caches", "让各核心看到同一份数据的更新，是对称多处理的硬件条件。", "Keeps updates visible across cores so symmetric multiprocessing can share data safely.", "缓存一致性", "Cache coherence");
        add("兼容沙箱", "Compatibility sandbox", "模拟旧系统调用和硬件，让旧软件继续运行。跨架构转译会占用算力。", "Emulates old system calls and hardware to keep legacy software running. Translation uses processing power.");
        add("内核级隔离", "Kernel isolation", "将应用和内核权限分开，降低作弊、篡改和盗版风险。", "Separates application privileges from kernel privileges to reduce cheating, tampering and piracy.", "内核隔离", "");
        add("硬件特权环", "Hardware privilege rings", "处理器划分不同的访问权限，让内核能保护关键内存。", "Processor privilege levels let the kernel protect sensitive memory from applications.", "特权环", "Privilege rings");
        add("硬件虚拟化", "Hardware virtualization", "隔离每台虚拟主机的内存与运行环境，使同一台设备能承载多个云端客户。", "Isolates guest memory and execution so one machine can host multiple cloud customers.", "硬件虚拟化扩展", "Hardware virtualization extensions");
        add("应用二进制接口", "Application binary interface", "规定编译后的程序怎样调用系统。保留旧约定能兼容老软件，却会增加维护负担。", "Rules for how compiled programs call the system. Preserving old rules keeps software working at a maintenance cost.", "", "ABI");
        add("ABI 垫片", "ABI shim", "把旧调用转成新系统能处理的形式。累积的兼容层会占用资源并增加维护工时。", "Adapts old calls to the new system. Each retained layer adds resource use and maintenance work.", "兼容垫片|ABI垫片|兼容层", "ABI shims|Compatibility layer");
        add("驱动认证", "Driver certification", "确认系统驱动能在指定机型上工作。认证失效后，须重新认证才能恢复新机预装。", "Checks drivers for a specific model. If certification lapses, renew it to resume preloads on new units.", "", "Driver recertification");
        add("原始设备制造商", "Original equipment manufacturer", "这里指预装系统的设备厂商。签约并认证后，指定机型的新增出货才计入预装。", "A device maker that preloads the OS. Only new shipments of the contracted model count after certification.", "", "OEM");
        add("免费开源内核", "Free open-source kernel", "OpenCore 允许厂商采用并修改内核。自家服务可带来收入，分叉版本可能不带这些服务。", "OpenCore lets manufacturers adapt the kernel. Bundled services earn revenue, but forks may omit them.", "开源内核", "OpenCore");
        add("分叉风险", "Fork risk", "厂商另做系统分支、舍弃自家服务的可能性。提高服务捆绑比例能减少分叉，但会增加反垄断压力。", "The chance a vendor ships a variant without your services. More bundling reduces forks but raises antitrust pressure.");
        add("参考设备", "Reference hardware", "用来检验内核研究条件的机型。缺少所需硬件时，可换用合格机型。", "The device used to check kernel research requirements. Switch models if a required feature is missing.", "参考机型|参考板", "Reference machine|Reference board");

        // Hardware design and performance
        add("指令集", "Instruction set", "处理器能执行的指令及其规则。不同架构各有对应的汇编语言，换架构时需检查旧程序兼容性。", "The instructions a processor understands. Each ISA has its own assembly language, so check old software before switching.", "指令集架构", "ISA|Instruction set architecture");
        add("精简指令集", "Reduced instruction set computing", "用较简单的指令组合完成任务。改用这类核心时要为编译器适配新目标。", "Builds operations from simple instructions. Switching to this core calls for a retargeted compiler.", "", "RISC");
        add("复杂指令集", "Complex instruction set computing", "单条指令可完成较复杂的操作。选择兼容型核心可沿用旧指令。", "Individual instructions can perform complex operations. A compatible core can retain legacy instructions.", "", "CISC");
        add("微架构", "Microarchitecture", "核心内部执行指令的设计。即便沿用原指令集，改变内部设计也会产生研发工时。", "How a core executes instructions internally. A redesign takes engineering work even when the ISA stays the same.");
        add("中央处理器", "Central processing unit", "执行游戏逻辑和系统任务。评估游戏性能时要扣除内核占用的处理能力。", "Runs game logic and system tasks. Allow for kernel overhead when estimating game performance.", "", "CPU");
        add("图形处理器", "Graphics processing unit", "并行处理图形运算。评估画面负载时要看它能否及时绘完每一帧。", "Processes graphics in parallel. Check whether it can draw each frame in time for the target frame rate.", "", "GPU");
        add("帧率", "Frame rate", "每秒显示的画面数。把预估值与目标值对照，可判断当前机型能否流畅运行项目。", "Frames displayed per second. Compare the estimate with the target to judge how smoothly a project will run.", "每秒帧数", "FPS|Frames per second|Framerate");
        add("算力", "Compute capacity", "设备在一定时间内能完成的运算量。系统占用和旧指令转译都会减少项目可用的算力。", "How much work a device can perform over time. System tasks and legacy translation leave less for the project.", "综合算力|运算吞吐量", "Processing power|Compute throughput|Advertised compute");
        add("核心利用率", "Core utilization", "处理器核心实际参与工作的程度。若任务难以并行，增加核心也可能留下闲置算力。", "How much of the available core capacity is busy. Extra cores can sit idle when work is hard to split.");
        add("工作线程", "Worker thread", "负责分担任务的执行单元。把可并行的工作分给多个线程，才能利用更多核心。", "An execution thread that handles part of a job. Splitting independent work across threads puts more cores to use.", "", "Worker threads");
        add("浮点指令", "Floating-point instructions", "处理带小数的数值。设计芯片时可选用这组扩展来支持相关运算。", "Instructions for fractional values. Enable this chip extension to support floating-point calculations.");
        add("向量指令", "Vector instructions", "一条指令同时处理多份数据。设计芯片时，架构复杂度要达到该扩展的要求。", "One instruction processes several values at once. The chip design must meet the complexity requirement.");
        add("内存", "Random access memory", "运行时存放代码和素材的空间。扣除系统占用后，剩余容量不足时需要分页或缩小工作集。", "Holds active code and assets. If they exceed the RAM left by the system, enable paging or shrink the working set.", "物理内存|内存等级", "RAM|Physical memory|RAM tier");
        add("可寻址内存", "Addressable memory", "程序能用地址访问的内存范围。达到寻址上限后，单纯增加物理内存无法让进程装下更多素材。", "Memory a program can reach with its addresses. Adding RAM alone cannot lift the address limit for one process.", "寻址上限|寻址墙", "Address limit|Address ceiling");
        add("工作集", "Working set", "程序当前要用的代码和数据。压缩工作集能省内存和存储空间，但会消耗算力。", "Code and data in active use. Compression saves memory and storage at the cost of processing power.");
        add("独立显存", "Split graphics memory", "专供图形处理使用的内存。选择这种布局时，要分别核对图形和程序的内存需求。", "Memory reserved for graphics. Check graphics and program needs against their separate budgets.", "显存", "VRAM|Video memory|Dedicated graphics memory");
        add("统一内存", "Unified memory", "处理器和图形单元共享同一块内存。游戏逻辑和图形素材要一起算入容量预算。", "The CPU and graphics unit share one pool. Budget for game logic and graphics assets together.");
        add("内存带宽", "Memory bandwidth", "内存每秒能传送的数据量。数据供应跟不上时，处理器会等待，即使容量仍有剩余。", "How much data memory transfers per second. A processor can stall for data even when space remains.", "DRAM 带宽", "DRAM bandwidth");
        add("存储带宽", "Storage bandwidth", "存储设备每秒能读写的数据量。高清素材的流式加载可能受它限制。", "How much data storage can read or write per second. It can limit streaming of high-resolution assets.", "磁盘带宽", "Disk bandwidth");
        add("可编程着色器", "Programmable shaders", "由程序控制图形单元如何绘图。研发统一图形接口时要有支持它的参考设备。", "Programs that control how graphics are drawn. The unified graphics API needs a device that supports them.", "", "Programmable shader");
        add("标准化总线", "Standardized bus", "让不同设备按统一规则传递数据。研究硬件抽象层时需要这种连接方式。", "A common way for devices to exchange data. Required for hardware abstraction layer research.");
        add("功耗", "Power draw", "设备运转时消耗的电功率。超过散热上限时，硬件评估会标出阻塞。", "Electrical power a device uses. Exceeding its cooling limit blocks the hardware check.", "", "Power consumption");
        add("散热上限", "Cooling limit", "散热系统能持续带走的热量上限。功耗超标时需要加强散热或调整配置。", "The heat the cooling system can remove continuously. Improve cooling or reduce power demand if exceeded.", "散热能力", "Cooling capacity|Thermal limit");
        add("跨代兼容", "Cross-generation compatibility", "让新设备运行旧软件。可内置旧芯片，也可用算力转译旧指令。", "Lets a new device run older software. Embed the old chip or spend processing power translating its instructions.", "向下兼容|向后兼容", "Backward compatibility");
        add("主机固件", "Console firmware", "随主机运行的底层软件。硬件设计中可通过固件限制设备的通用算力。", "Low-level software built into a console. It can restrict the processing power available for general use.", "固件", "Firmware");

        // Chip design, fabrication and supply
        add("只读存储器", "Read-only memory", "存放固定程序和数据的芯片。采用卡带时，扩大容量会推高单件成本。", "Stores fixed programs and data. Larger ROM chips raise the cost of each cartridge.", "", "ROM");
        add("时钟频率", "Clock frequency", "处理器每秒运行的时钟周期数。提高频率时，还要考虑功耗和散热限制。", "Processor cycles per second. Check power and cooling limits when raising the clock speed.", "主频", "Clock speed|GHz|MHz");
        add("封测", "Packaging and testing", "把芯片封装后检验成品。封测能力不足时，即使原片够用也要减少订单或换厂。", "Packages and tests chips. Limited capacity here can force smaller orders or a change of supplier even with enough wafers.");
        add("良品/片", "Good dies per wafer", "每片晶圆预计能产出的合格裸片数量。估算订单所需晶圆时要看这个数。", "Usable dies expected from each wafer. Use this to estimate the number of wafers an order requires.");
        add("专用集成电路", "Application-specific integrated circuit", "为特定用途定制的芯片。硬件方案选择定制芯片后，才可安排风险试产。", "A chip tailored to a specific purpose. Risk production requires a custom chip design.", "定制 ASIC", "ASIC|Custom ASIC");
        add("电子设计自动化", "Electronic design automation", "辅助设计和验证芯片的工具。工具成熟度会影响流片失败的风险。", "Tools for designing and checking chips. Their maturity affects the risk of a failed tape-out.", "", "EDA");
        add("形式化验证", "Formal verification", "用数学规则检查电路是否符合设计要求。覆盖率是评估流片风险的依据之一。", "Checks a circuit against precise design rules. Coverage helps determine tape-out risk.");
        add("流片", "Tape-out", "把定稿的芯片设计交给工厂制造样片。若验证失败，就不能按原计划转入量产。", "Sends the final chip design for sample fabrication. Failed validation can delay mass production.", "流片验证", "Tapeout");
        add("晶圆", "Wafer", "一片能同时制造多枚芯片的薄片。每片能切出多少合格芯片，决定材料成本如何分摊。", "A disc on which many chips are made together. Its cost is spread across the usable chips it yields.", "", "Wafers");
        add("晶圆厂", "Fabrication plant", "制造晶圆的工厂。自建产线需要设备投资，也可把生产订单交给代工厂。", "A factory that processes wafers. Invest in equipment for your own line or place orders with a foundry.", "晶圆制造", "Fab|Wafer fab");
        add("裸片", "Silicon die", "从晶圆上切下的单块电路。面积越大，一片晶圆能排下的数量通常越少。", "One circuit cut from a wafer. Larger dies generally mean fewer chips per wafer.", "晶粒|裸晶", "Die area|Silicon dies");
        add("制程节点", "Fabrication node", "芯片制造工艺的代际。选择节点时要核对产线能力、晶圆成本和良率。", "A generation of chip manufacturing technology. Check line support, wafer cost and yield before choosing one.", "制程工艺|制程", "Process node|Process technology");
        add("制程成熟度", "Process maturity", "产线对工艺的掌握程度。自制完工和代工到货都能积累生产经验。", "How well a process is mastered. Both in-house completions and foundry deliveries build experience.");
        add("极紫外光刻", "Extreme ultraviolet lithography", "用极短波长的光在晶圆上形成精细图案。评估先进制程时要考虑相应成本。", "Uses very short wavelengths to print fine patterns on wafers. Factor the cost into advanced process choices.", "", "EUV");
        add("缺陷密度", "Defect density", "单位面积内平均有多少制造缺陷。密度越高，裸片因缺陷报废的风险越大。", "Average manufacturing defects per unit area. Higher density raises the chance of losing a die.", "", "D0");
        add("良率", "Manufacturing yield", "一批产品中达到要求的比例。合格品越少，每件就要分摊更多制造成本。", "The fraction of output that meets specifications. Fewer good units mean higher manufacturing cost per unit.", "晶圆良率", "Wafer yield|Chip yield|Yield factor");
        add("可修复区冗余", "Repairable region redundancy", "预留备用单元替代有缺陷的部分。能挽救部分芯片，但会占用裸片面积。", "Spare units replace faulty sections. They can save defective chips but take up die area.", "备用单元", "Spare groups");
        add("芯片分档", "Chip binning", "按实测频率和功耗划分型号。达不到高档标准的芯片仍可能作为降级款出售。", "Sorts chips by tested frequency and power. Chips below the top specification may still sell as lower-tier models.", "晶圆分档|功耗分档", "Binning|Binned SKU");
        add("库存单位", "Stock keeping unit", "用来区分具体商品型号的编号。分档销售账按型号分别统计单价、销量和余货。", "Identifies a particular product variant. The binning ledger tracks prices, sales and remaining stock separately for each one.", "", "SKU");
        add("小芯片封装", "Chiplet packaging", "把多块较小的裸片组合成一颗芯片。小裸片有利于减少缺陷损失，但组装也会损失良率。", "Combines smaller dies in one package. Smaller dies can reduce defect losses, but assembly adds its own yield risk.", "", "Chiplet|Chiplets");
        add("芯片封装", "Chip packaging", "把裸片保护起来并接出电路。设计采用多块裸片时，还要核对封装能力。", "Protects dies and connects them to external circuits. Check packaging support for designs that combine several dies.", "先进封装", "Advanced packaging");
        add("风险试产", "Risk production", "在常规验证完成前试制芯片。可提前投产，代价是承担较高的缺陷风险。", "Starts making chips before normal validation is complete. An earlier start carries greater defect risk.");
        add("代工厂", "Contract manufacturer", "受托为其他公司生产设备或芯片。下单时要比较报价、可用产能和交期。", "Makes hardware or chips for other companies. Compare prices, available capacity and delivery dates before ordering.", "", "Foundry|Foundries");
        add("稼动率", "Fab utilization", "实际使用的产能占可用产能的比例。扩产前可据此判断现有设备还有多少余量。", "The share of available capacity in use. Check how much room existing equipment has before expanding.", "", "Equipment utilization");
        add("第二供应源", "Second source", "获准生产同款产品的另一家供应商。签约时要看授权是否允许另找供货方。", "Another supplier authorized to make the same product. Check the contract before arranging an alternative supply.");

        // Programming languages and development tools
        add("编程语言", "Programming language", "编写游戏和软件所用的语言。选择时要检查目标机型是否有对应的工具链或运行环境。", "The language used to write a game or application. Check for a toolchain or runtime on the target device.", "开发语言", "Programming languages");
        add("汇编语言", "Assembly language", "用助记符表示处理器指令。列表把汇编合并显示，实际采用的版本由目标平台指令集决定。", "Represents machine instructions with short names. The list groups variants together, but the target ISA determines which one is used.", "汇编", "Assembly languages");
        add("编译器", "Compiler", "把源代码转换成目标设备能执行的程序。工具成熟度会影响系统能否对外发行。", "Converts source code into a program for the target device. Compiler maturity affects eligibility for external OS distribution.", "编译器成熟度", "Compilers|Compiler maturity");
        add("编译器后端", "Compiler backend", "把经过处理的代码转换为目标指令。更换指令集时，需要能生成新指令的后端。", "Generates instructions for the target processor. A new ISA needs a backend that can emit its instructions.", "可重定向的编译器后端", "Retargetable backend");
        add("中间表示", "Intermediate representation", "编译过程中使用的通用代码形式。适配多种处理器时，不同后端可以共用前面的处理步骤。", "A shared code format inside a compiler. Backends for different processors can reuse earlier compilation stages.");
        add("工具链", "Toolchain", "配合使用的编译、构建和调试工具。开发第三方系统上的项目之前，需部署目标系统所需的工具。", "The tools used to compile, build and debug software. Deploy the required tools before developing for a third-party OS.", "开发工具链", "Toolchains");
        add("软件开发工具包", "Software development kit", "面向特定平台的开发工具、接口和资料。易用程度影响开发者适配该平台的难度。", "Tools, interfaces and documentation for a platform. A more accessible kit makes platform adaptation easier.", "开发套件|开发工具包", "SDK");
        add("应用程序接口", "Application programming interface", "规定软件怎样调用系统或组件。不同平台采用不同接口时，移植需要额外适配。", "Defines how programs call a system or component. Ports need extra work when platforms expose different interfaces.", "应用编程接口", "API|APIs");
        add("标准库", "Standard library", "语言随附的常用功能集合。比较语言生态时，可查看它能提供多少现成功能。", "Common functions supplied with a language. Check library support when comparing language ecosystems.", "编译器标准库", "Standard libraries");
        add("第三方库", "Third-party libraries", "其他开发者提供的可复用代码。语言总览把它与官方标准库分开评估。", "Reusable code provided by outside developers. The language overview rates it separately from the standard library.", "", "Third-party library");
        add("运行指数", "Runtime index", "比较不同编程语言运行表现的指标。选语言时还要看工具和代码库是否完善。", "Compares language runtime performance. Consider available tools and libraries alongside this figure.");
        add("语言生态", "Language ecosystem", "围绕语言形成的工具、代码库、文档和社区。生态评分可帮助判断采用该语言能获得多少支持。", "The tools, libraries, documentation and community around a language. Its ecosystem score helps gauge available support.", "生态评分", "Ecosystem score");

        // Connectivity and hosted services
        add("互联网接入商", "Internet service provider", "向用户提供联网线路的运营商。线路数量和骨干带宽都会限制可服务的用户。", "Provides internet access to customers. Access lines and backbone bandwidth limit how many users it can serve.", "通信运营商", "ISP");
        add("接入线路", "Access lines", "把用户接入运营商网络的线路。线路不足时，单独升级骨干网也无法接入更多用户。", "Connect customers to their provider. Backbone upgrades alone cannot connect new users if lines run out.", "最后一公里", "Last mile");
        add("区域路由器", "Regional router", "转发本地区的网络数据。流量超过转发能力时，本地下载也会受影响。", "Forwards regional traffic. When demand exceeds its capacity, even local downloads can slow down.");
        add("交换中心", "Internet exchange", "不同网络互相传递数据的节点。这里拥堵时，跨网访问会变慢。", "A point where networks exchange traffic. Congestion here slows transfers between networks.");
        add("骨干链路", "Backbone link", "承载大量汇总流量的主干线路。容量不足时，多条接入线路会同时受限。", "A high-capacity route carrying combined traffic. A bottleneck here can slow many customers at once.", "骨干带宽|骨干网|区域骨干", "Backbone bandwidth|Regional backbone");
        add("国际出口", "International gateway", "国内网络通往境外的连接。跨境流量拥堵时，可扩建出口缓解瓶颈。", "Connects domestic networks to overseas destinations. Expand it when international traffic backs up.");
        add("内容缓存", "Content cache", "在用户附近保留常用内容的副本。命中时可直接下载，减轻上游链路压力。", "Stores popular files near customers. Local downloads reduce the load on upstream links.", "", "Content caching");
        add("缓存命中率", "Cache hit rate", "由本地缓存满足的请求比例。存储空间和缓存吞吐能力都会限制可分担的下载量。", "The share of requests served locally. Cache space and throughput both limit how much traffic it can handle.");
        add("峰值负载", "Peak load", "网络路径上最忙环节的需求与容量之比。优先升级这个环节，才能缓解拥堵。", "Demand relative to capacity at the busiest point on the route. Upgrade that bottleneck first.");
        add("交互质量", "Interactive quality", "反映联网操作的响应表现。延迟较高时，即使下载很快，联机操作也可能迟缓。", "Measures responsiveness during online play. High latency can delay input even when downloads are fast.");
        add("下载质量", "Download quality", "反映线路在当前拥堵程度下的下载表现。缓存命中能绕过部分拥堵路段。", "Shows how well downloads perform under current load. Cache hits bypass congested parts of the route.");
        add("往返时延", "Round-trip time", "数据到达对端并返回所需的时间。时间越长，联网操作的反馈越慢。", "Time for data to reach its destination and return. Longer trips delay feedback during online play.", "往返延迟|网络延迟", "RTT|Network latency");
        add("网络带宽", "Network bandwidth", "线路每秒能传送的数据量。多人共享同一链路时，总需求超过带宽就会拥堵。", "How much data a link can carry per second. Congestion begins when combined demand exceeds capacity.", "串流带宽", "Streaming bandwidth");
        add("虚拟专用服务器", "Virtual private server", "在共享硬件上隔离运行的服务器。硬件虚拟化让不同客户拥有独立的运行环境。", "An isolated server on shared hardware. Virtualization keeps customer workloads separate.", "", "VPS");
        add("游戏托管", "Game hosting", "用服务器容量承接游戏连接。收入依据实际提供的连接结算，闲置容量可出租。", "Provides server capacity for game connections. Revenue depends on connections actually served, and spare capacity can be rented out.", "云托管", "Cloud hosting");
        add("自托管", "Self-hosting", "用自己的服务器承载连接。客户转为自托管后，原服务商不再靠这些连接收费。", "Running connections on your own servers. When customers switch, their previous host loses that billable traffic.");
        add("云游戏串流", "Cloud game streaming", "由远端设备运行游戏并把画面传给玩家。可触达本地硬件用户以外的客户，但需承担算力设备和带宽成本。", "Runs games remotely and streams video to players. This reaches users beyond the local hardware base but adds equipment and bandwidth costs.", "云游戏", "Game streaming|Cloud gaming");
    }
}
