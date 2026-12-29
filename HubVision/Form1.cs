using HubVision.Interface;
using HubVision.Controllers;
using HubVision.Detectors;
using HubVision.Helpers;
using HubVision.Models;
using System.IO.Ports;
using System.Text;
using Sunny.UI;
namespace HubVision
{
    public partial class Form1 : UIForm
    {
        // 相机管理类：界面上所有相机操作都通过它
        private CameraManager _cameraManager;
        // 通信管理类：通信界面所有操作都通过它
        private CommManager _commManager;
        // 当前选中的相机编号（简化：单相机场景）
        private int CamId => cmbCameraList.SelectedIndex < 0 ? 0 : cmbCameraList.SelectedIndex;
        // 当前采集中的相机编号：由UI线程在开始采集时写入，回调线程只读（不能在回调里读控件！）
        private int _activeCamId = 0;
        // 单次模式标志：true=抓到一帧显示后自动停止采集
        private volatile bool _singleShot = false;
        // 防重入标志：上一帧还没显示完时丢弃新帧（回调频率高时保护UI）
        private bool _showing = false;
        // _showing的线程安全保护（回调线程和UI线程都会读写）
        private readonly object _showLock = new object();
        // ==================== 检测模块字段 ====================
        // YOLO ONNX 推理器
        private YoloOnnxDetector _detector;
        // 检测流程控制器：单次/连续检测的状态机、队列、消费循环都在里面
        private DetectionController _detectCtrl;
        // 两个界面日志器（通信日志、检测日志）
        private UiLogger _commLog;
        private UiLogger _detectLog;
        public Form1()
        {
            InitializeComponent();
            // SunnyUI的UIUpDownTextBox：Type属性不被设计器序列化（每次重新生成会丢回Integer），
            // 必须在代码里设；否则DoubleValue会在窗口显示时被整数模式清零
            udnConftxt.Type = UITextBox.UIEditType.Double;
            udnConftxt.DoubleValue = 0.5;
            udnIoutxt.Type = UITextBox.UIEditType.Double;
            udnIoutxt.DoubleValue = 0.25;
            // 日志器与检测控制器（相机回调只调 _detectCtrl.OnFrame，检测状态机在控制器里）
            _commLog = new UiLogger(dgvConmunactionLog);
            _detectLog = new UiLogger(dgvLog);
            _detector = new YoloOnnxDetector();
            _detectCtrl = new DetectionController(_detector, picDetectImage, _detectLog,
                camId => { if (_cameraManager != null && _cameraManager.IsOpen(camId)) _cameraManager.Stop(camId); });
            // 删除按钮列显示"删除"文字（按钮列不设值时默认空白）
            var delCol = (DataGridViewButtonColumn)dgvConmunactionState.Columns["Delete"];
            delCol.UseColumnTextForButtonValue = true;
            delCol.Text = "删除";
        }
        // ===== 扫描相机：枚举结果填入下拉框 =====
        private void btnReFrush_Click(object sender, System.EventArgs e)
        {
            _cameraManager ??= new CameraManager("Hik"); // 首次扫描时创建（枚举内会自动初始化SDK）
            // 订阅帧到达事件（只需订阅一次，??=保证只创建一次管理类）
            _cameraManager.FrameReady -= Camera_FrameReady; // 防重复订阅
            _cameraManager.FrameReady += Camera_FrameReady;
            cmbCameraList.Items.Clear();
            var list = _cameraManager.Scan();
            if (list.Count == 0)
            {
                MessageBox.Show("未发现相机，请检查连接后重试", "提示");
                return;
            }
            cmbCameraList.Items.AddRange(list.ToArray());
            cmbCameraList.SelectedIndex = 0; // 默认选中第一台
        }
        // ===== 帧到达（SDK线程触发，必须Invoke封送回UI线程才能碰控件！）=====
        private void Camera_FrameReady(int cameraId, System.Drawing.Bitmap frame)
        {
            if (cameraId != _activeCamId) { frame.Dispose(); return; } // 不碰控件，只比普通字段
            // 检测帧分流交给控制器（内部克隆帧，不影响下面的界面显示）
            _detectCtrl.OnFrame(frame, cameraId);
            lock (_showLock)
            {
                if (_showing) { frame.Dispose(); return; } // 显示不过来就丢帧，防止堆积
                _showing = true;
            }
            try
            {
                // BeginInvoke：把更新动作"扔给"UI线程排队就返回，不等待——
                // 若用同步Invoke，UI线程在StopGrabbing时等回调退出，回调又等UI，死锁！
                BeginInvoke(new Action(() =>
                {
                    var old = picLiveImage.Image;
                    picLiveImage.Image = frame;  // 图像所有权交给PictureBox
                    old?.Dispose();              // 释放旧图防内存增长
                    lock (_showLock) { _showing = false; } // 显示完了才允许下一帧进来
                    if (_singleShot)             // 单次模式：抓到这张就自动停
                    {
                        _singleShot = false;
                        _cameraManager.Stop(_activeCamId); // 回调已退出，此处Stop不会死锁
                    }
                }));
            }
            catch (ObjectDisposedException)
            {
                // 窗口已关闭时回调还在触发，忽略即可
                frame.Dispose();
                lock (_showLock) { _showing = false; }
            }
        }
        // ===== 打开相机 =====
        private void btnOpenCamera_Click(object sender, EventArgs e)
        {
            if (cmbCameraList.SelectedIndex < 0) { MessageBox.Show("请先刷新并选择相机"); return; }
            if (!_cameraManager.Open(CamId))
            {
                MessageBox.Show("相机打开失败", "提示");
                return;
            }
            _cameraManager.Continuous(CamId); // 打开成功后默认连续采集模式
        }
        // ===== 关闭相机（先停采集再关，防止句柄占用）=====
        private void btnCloseCamera_Click(object sender, EventArgs e)
        {
            if (cmbCameraList.SelectedIndex < 0) return;
            if (!_cameraManager.IsOpen(CamId)) return; // 没打开就点关闭：直接忽略，防止空引用
            _cameraManager.Stop(CamId);
            _cameraManager.Close(CamId);
            picLiveImage.Image = null;
        }
        // ===== 开始采集：按上方单选框选择的模式执行 =====
        private void btnStartGrab_Click(object sender, EventArgs e)
        {
            if (!_cameraManager.IsOpen(CamId)) { MessageBox.Show("请先打开相机", "提示"); return; }
            _activeCamId = CamId; // 记下采集中相机，回调线程只读这个字段，不碰控件
            ReadCameraParamsToUI(); // 把相机当前参数读到图像参数区
            if (rbtnContinuousGrab.Checked) // 连续采集：一直采到点停止
            {
                _singleShot = false;
                _cameraManager.Continuous(CamId);
                _cameraManager.Start(CamId);
            }
            else // 单次采集：抓一张后自动停
            {
                _singleShot = true;
                _cameraManager.Single(CamId);
                _cameraManager.Start(CamId); // 来一帧回调显示后，在显示完成后自动Stop
            }
        }
        // ===== 设置参数：把界面上填的曝光/增益写入相机 =====
        private void btnSetParam_Click(object sender, EventArgs e)
        {
            if (!_cameraManager.IsOpen(CamId)) { MessageBox.Show("请先打开相机", "提示"); return; }
            var p = new CameraParams
            {
                CameraId = CamId,
                Width = 0,   // 宽高只读展示，不从界面写入
                Height = 0,
                Exposure = (float)udExporeTime.Value,
                Gain = (float)udGain.Value
            };
            _cameraManager.SetParams(CamId, p);
            ReadCameraParamsToUI(); // 写完回读验证：界面显示的是相机实际生效值
        }
        // 读取相机参数填到图像参数区（宽、高、曝光、增益）
        private void ReadCameraParamsToUI()
        {
            var p = _cameraManager.GetParams(CamId);
            if (p == null) return; // 读取失败已由底层记日志，界面保持原值
            txtImageWidth.Text = p.Width.ToString();
            txtImageHeight.Text = p.Height.ToString();
            // NumericUpDown有Min/Max范围，超出会抛异常，先夹到范围内再赋值
            udExporeTime.Value = ClampDecimal((decimal)p.Exposure, udExporeTime.Minimum, udExporeTime.Maximum);
            udGain.Value = ClampDecimal((decimal)p.Gain, udGain.Minimum, udGain.Maximum);
            // 控件范围动态适配相机（每款相机范围不同，不写死）
            udExporeTime.Minimum = (decimal)p.ExposureMin;
            udExporeTime.Maximum = (decimal)p.ExposureMax;
            udExporeTime.Increment = p.ExposureInc <= 0 ? 1 : (decimal)p.ExposureInc;
            udGain.Minimum = (decimal)p.GainMin;
            udGain.Maximum = (decimal)p.GainMax;
            udGain.Increment = p.GainInc <= 0 ? 1 : (decimal)p.GainInc;
        }
        // 把数值夹在[min,max]范围内
        private static decimal ClampDecimal(decimal v, decimal min, decimal max)
            => v < min ? min : (v > max ? max : v);
        // ===== 停止采集 =====
        private void btnStopGrab_Click(object sender, EventArgs e)
        {
            _cameraManager.Stop(CamId);
        }
        // ==================== 通信界面 ====================
        // 创建通信通道：isNetwork=true走IP+端口，false走串口参数
        private void CreateComm(bool isNetwork)
        {
            _commManager ??= new CommManager();
            _commManager.StatusChanged -= Comm_StatusChanged;
            _commManager.StatusChanged += Comm_StatusChanged;
            _commManager.DataReceived -= Comm_DataReceived;
            _commManager.DataReceived += Comm_DataReceived;
            try
            {
                string kind = cmbConmunactionType.Text.Trim().Replace("通信", ""); // 兼容"串口通信"写法
                string name = txtComnunactionName.Text.Trim();
                if (name == "") { MessageBox.Show("请先填写通信名称"); return; }
                IComm comm;
                if (kind == "串口")
                {
                    if (isNetwork) { MessageBox.Show("当前类型是串口，请点串口区的创建按钮"); return; }
                    comm = _commManager.Create(kind, name, ip: "", port: 0,
                        serialPort: cmbSerialNum.Text.Trim(),
                        baud: int.Parse(txtBTL.Text),
                        dataBits: int.Parse(txtDataW.Text),
                        stopBits: ParseStopBits(txtStopW.Text),
                        parity: ParseParity(cmbJYW.Text));
                }
                else
                {
                    if (!isNetwork) { MessageBox.Show("当前类型是网络通信，请点TCP区的创建按钮"); return; }
                    comm = _commManager.Create(kind, name,
                        ip: txtTCPIP.Text.Trim(), port: int.Parse(txtTCPPort.Text));
                }
                // 通信列表加一行：名称/类型/状态/操作按钮，行Tag存名称用于后续查找
                int idx = dgvConmunactionState.Rows.Add(name, comm.Type, "未连接", "连接");
                dgvConmunactionState.Rows[idx].Tag = name;
                _commLog.Log("信息", $"通道[{name}]({comm.Type})已创建");
            }
            catch (Exception ex)
            {
                MessageBox.Show("创建失败:" + ex.Message);
            }
        }
        private void btnCreateTCP_Click(object sender, EventArgs e) => CreateComm(true);  // TCP区创建
        private void btnCreateSerial_Click(object sender, EventArgs e) => CreateComm(false); // 串口区创建
        // 通信列表操作列点击：连接/断开切换（状态列由Comm_StatusChanged统一刷新）
        private void dgvConmunactionState_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            string name = dgvConmunactionState.Rows[e.RowIndex].Tag?.ToString();
            // 删除列：断开连接 + 从管理器和表格中移除
            if (e.ColumnIndex == dgvConmunactionState.Columns["Delete"].Index)
            {
                if (MessageBox.Show($"确定删除通道[{name}]？", "确认", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                _commManager?.Remove(name);
                dgvConmunactionState.Rows.RemoveAt(e.RowIndex);
                _commLog.Log("信息", $"通道[{name}]已删除");
                return;
            }
            if (e.ColumnIndex != dgvConmunactionState.Columns["Set"].Index) return;
            var comm = _commManager?.Find(name);
            if (comm == null) { MessageBox.Show("通道不存在"); return; }
            if (comm.IsOpen)
            {
                comm.Close();
                // Close不触发StatusChanged事件，这里手动刷新，否则界面还显示"已连接"
                dgvConmunactionState.Rows[e.RowIndex].Cells["ConnectStatue"].Value = "未连接";
                dgvConmunactionState.Rows[e.RowIndex].Cells["Set"].Value = "连接";
                _commLog.Log("状态", $"[{name}] 已断开");
            }
            else
            {
                bool ok = comm.Open();
                if (!ok) _commLog.Log("错误", $"[{name}] 连接失败");
            }
        }
        // 通道状态变化（连接成功/断线/断开）→ 刷新状态列+写日志
        private void Comm_StatusChanged(string name, string status)
        {
            BeginInvoke(new Action(() =>
            {
                foreach (DataGridViewRow row in dgvConmunactionState.Rows)
                {
                    if (row.Tag?.ToString() != name) continue;
                    bool open = _commManager?.Find(name)?.IsOpen == true;
                    row.Cells["ConnectStatue"].Value = open ? "已连接" : "未连接";
                    row.Cells["Set"].Value = open ? "断开" : "连接";
                }
                _commLog.Log("状态", $"[{name}] {status}");
            }));
        }
        // 收到数据（接收线程触发）→ 解码写日志（BeginInvoke封送，遵守死锁铁律）
        private void Comm_DataReceived(string name, byte[] data)
        {
            string text = Encoding.UTF8.GetString(data);
            BeginInvoke(new Action(() => _commLog.Log("接收", $"[{name}] {text}")));
            // 字符触发检测：系统设置里开关打开且收到触发字符 → 触发一次单次检测
            if (uiSwitch1.Active && text.Trim() == uiTextBox4.Text.Trim())
            {
                BeginInvoke(new Action(TryTriggerSingleDetect));
            }
        }
        // 自动就位相机：没创建管理类就创建（含枚举），没打开就自动打开（默认连续模式）
        private bool EnsureCameraReady()
        {
            _cameraManager ??= new CameraManager("Hik");
            _cameraManager.FrameReady -= Camera_FrameReady; // 防重复订阅
            _cameraManager.FrameReady += Camera_FrameReady;
            // 没枚举过就先扫描：Connect 的校验依赖枚举结果（_cameraNames），空列表直接判"ID无效"
            if (cmbCameraList.Items.Count == 0)
            {
                var list = _cameraManager.Scan();
                if (list.Count == 0) return false; // 扫不到相机
                cmbCameraList.Items.AddRange(list.ToArray());
                cmbCameraList.SelectedIndex = 0;
            }
            if (!_cameraManager.IsOpen(CamId))
            {
                if (!_cameraManager.Open(CamId)) return false;
                _cameraManager.Continuous(CamId);
            }
            return true;
        }
        // 触发单次检测（字符触发和单次按钮共用）：校验相机和模型后启动单帧采集
        // 从界面控件同步阈值到控制器（只在UI线程调用，避免跨线程读控件）
        private void SyncThresholds()
            => _detectCtrl.SyncThresholds((float)udnConftxt.DoubleValue, (float)udnIoutxt.DoubleValue);
        private void TryTriggerSingleDetect()
        {
            SyncThresholds();
            if (!EnsureCameraReady())
            { _detectLog.Log("错误", "触发失败：相机打开失败"); return; }
            if (!_detector.IsLoaded)
            { _detectLog.Log("错误", "触发失败：模型未加载"); return; }
            if (_detectCtrl.IsContinuous) return; // 连续检测中忽略触发
            _activeCamId = CamId;
            _detectCtrl.TriggerOnce();
            _cameraManager.Single(CamId);
            _cameraManager.Start(CamId);
        }
        private static StopBits ParseStopBits(string s) => s.Trim() switch
        {
            "1.5" => StopBits.OnePointFive, "2" => StopBits.Two, _ => StopBits.One
        };
        // 校验位宽容解析：中文/英文都认，认不出按无校验
        private static Parity ParseParity(string s) => s.Trim() switch
        {
            "奇" or "奇校验" or "Odd" => Parity.Odd,
            "偶" or "偶校验" or "Even" => Parity.Even,
            _ => Parity.None
        };
        // ==================== 检测界面 ====================
        // ===== 加载模型："..."按钮弹文件框选ONNX =====
        private void btnLoadModel_Click(object sender, EventArgs e)
        {
            using var dlg = new OpenFileDialog();
            string modelDir = Path.Combine(Application.StartupPath, "ModelFiles");
            if (Directory.Exists(modelDir)) dlg.InitialDirectory = modelDir;
            dlg.Filter = "YOLO ONNX 模型|*.onnx";
            if (dlg.ShowDialog() != DialogResult.OK) return;
            try
            {
                _detector.LoadModel(dlg.FileName);
                cmbSelectModel.Text = Path.GetFileName(dlg.FileName);
                _detectLog.Log("信息", $"模型已加载：{Path.GetFileName(dlg.FileName)}");
            }
            catch (Exception ex)
            {
                _detectLog.Log("错误", "模型加载失败：" + ex.Message);
                MessageBox.Show("模型加载失败：" + ex.Message);
            }
        }
        // ===== 单次运行：抓一帧 → 检测 → 出结果 =====
        private void btnOnce_Click(object sender, EventArgs e)
        {
            if (!_detector.IsLoaded)
            { MessageBox.Show("请先加载模型"); return; }
            TryTriggerSingleDetect();
        }
        // ===== 连续运行：启动消费Task + 相机连续采集 =====
        private void btnOK_Click(object sender, EventArgs e)
        {
            if (!_detector.IsLoaded)
            { MessageBox.Show("请先加载模型"); return; }
            if (_detectCtrl.IsContinuous) return; // 已在运行
            SyncThresholds();
            _activeCamId = CamId;
            _detectCtrl.StartContinuous();   // 消费Task在控制器里启动
            _cameraManager.Continuous(CamId);
            _cameraManager.Start(CamId);
        }
        // ===== 停止运行 =====
        private void btnStop_Click(object sender, EventArgs e)
        {
            _detectCtrl.Stop();            // 停消费循环
            _cameraManager?.Stop(CamId);   // 停采集，不再来新帧
        }
        // 窗体关闭事件
        private void Form1_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (_cameraManager != null)
            {
                _cameraManager.FrameReady -= Camera_FrameReady; // 先退订，防止关窗后回调还来
                _cameraManager.Dispose();
                _cameraManager = null;
            }
            _commManager?.Dispose();
            _commManager = null;
            _detectCtrl?.Stop();    // 停检测循环
            _detector?.Dispose();   // 释放推理会话
            _detector = null;
        }
        // 设置相机参数
        private void btnGetParam_Click(object sender, EventArgs e)
        {
            ReadCameraParamsToUI();
        }
    }
}