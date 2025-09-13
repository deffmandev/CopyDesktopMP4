namespace vvb
{
    partial class Form1
    {
        /// <summary>
        ///  Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        ///  Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        ///  Required method for Designer support - do not modify
        ///  the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            startButton = new Button();
            stopButton = new Button();
            statusLabel = new Label();
            cpuLabel = new Label();
            gpuLabel = new Label();
            ramLabel = new Label();
            fileSizeLabel = new Label();
            realFpsLabel = new Label();
            audioLevelLabel = new Label();
            comboGpu = new ComboBox();
            labelGpu = new Label();
            comboEncoder = new ComboBox();
            labelEncoder = new Label();
            comboAudio = new ComboBox();
            labelAudio = new Label();
            comboBitrate = new ComboBox();
            labelBitrate = new Label();
            comboFps = new ComboBox();
            labelFps = new Label();
            gpu2Label = new Label();
            SuspendLayout();
            // 
            // startButton
            // 
            startButton.Location = new Point(12, 12);
            startButton.Name = "startButton";
            startButton.Size = new Size(136, 45);
            startButton.TabIndex = 0;
            startButton.Text = "Démarrer enregistrement";
            startButton.UseVisualStyleBackColor = true;
            startButton.Click += startButton_Click;
            // 
            // stopButton
            // 
            stopButton.Enabled = false;
            stopButton.Location = new Point(154, 12);
            stopButton.Name = "stopButton";
            stopButton.Size = new Size(136, 45);
            stopButton.TabIndex = 1;
            stopButton.Text = "Arrêter";
            stopButton.UseVisualStyleBackColor = true;
            stopButton.Click += stopButton_Click;
            // 
            // statusLabel
            // 
            statusLabel.AutoSize = true;
            statusLabel.Location = new Point(12, 60);
            statusLabel.Name = "statusLabel";
            statusLabel.Size = new Size(80, 15);
            statusLabel.TabIndex = 2;
            statusLabel.Text = "Statut : inactif";
            // 
            // cpuLabel
            // 
            cpuLabel.AutoSize = true;
            cpuLabel.Location = new Point(12, 85);
            cpuLabel.Name = "cpuLabel";
            cpuLabel.Size = new Size(58, 15);
            cpuLabel.TabIndex = 3;
            cpuLabel.Text = "CPU: N/A";
            // 
            // gpuLabel
            // 
            gpuLabel.AutoSize = true;
            gpuLabel.Location = new Point(12, 105);
            gpuLabel.Name = "gpuLabel";
            gpuLabel.Size = new Size(58, 15);
            gpuLabel.TabIndex = 4;
            gpuLabel.Text = "GPU: N/A";
            // 
            // ramLabel
            // 
            ramLabel.AutoSize = true;
            ramLabel.Location = new Point(12, 125);
            ramLabel.Name = "ramLabel";
            ramLabel.Size = new Size(61, 15);
            ramLabel.TabIndex = 5;
            ramLabel.Text = "RAM: N/A";
            // 
            // fileSizeLabel
            // 
            fileSizeLabel.AutoSize = true;
            fileSizeLabel.Location = new Point(12, 145);
            fileSizeLabel.Name = "fileSizeLabel";
            fileSizeLabel.Size = new Size(102, 15);
            fileSizeLabel.TabIndex = 6;
            fileSizeLabel.Text = "Fichier vidéo: N/A";
            // 
            // realFpsLabel
            // 
            realFpsLabel.AutoSize = true;
            realFpsLabel.Location = new Point(12, 165);
            realFpsLabel.Name = "realFpsLabel";
            realFpsLabel.Size = new Size(76, 15);
            realFpsLabel.TabIndex = 7;
            realFpsLabel.Text = "FPS réel: N/A";
            // 
            // audioLevelLabel
            // 
            audioLevelLabel.AutoSize = true;
            audioLevelLabel.Location = new Point(12, 185);
            audioLevelLabel.Name = "audioLevelLabel";
            audioLevelLabel.Size = new Size(105, 15);
            audioLevelLabel.TabIndex = 8;
            audioLevelLabel.Text = "Niveau audio: N/A";
            // 
            // comboGpu
            // 
            comboGpu.DropDownStyle = ComboBoxStyle.DropDownList;
            comboGpu.Location = new Point(414, 12);
            comboGpu.Name = "comboGpu";
            comboGpu.Size = new Size(300, 23);
            comboGpu.TabIndex = 9;
            // 
            // labelGpu
            // 
            labelGpu.AutoSize = true;
            labelGpu.Location = new Point(340, 16);
            labelGpu.Name = "labelGpu";
            labelGpu.Size = new Size(33, 15);
            labelGpu.TabIndex = 10;
            labelGpu.Text = "GPU:";
            // 
            // comboEncoder
            // 
            comboEncoder.DropDownStyle = ComboBoxStyle.DropDownList;
            comboEncoder.Location = new Point(414, 46);
            comboEncoder.Name = "comboEncoder";
            comboEncoder.Size = new Size(300, 23);
            comboEncoder.TabIndex = 11;
            // 
            // labelEncoder
            // 
            labelEncoder.AutoSize = true;
            labelEncoder.Location = new Point(320, 49);
            labelEncoder.Name = "labelEncoder";
            labelEncoder.Size = new Size(62, 15);
            labelEncoder.TabIndex = 12;
            labelEncoder.Text = "Encodage:";
            // 
            // comboAudio
            // 
            comboAudio.DropDownStyle = ComboBoxStyle.DropDownList;
            comboAudio.Location = new Point(414, 79);
            comboAudio.Name = "comboAudio";
            comboAudio.Size = new Size(300, 23);
            comboAudio.TabIndex = 13;
            // 
            // labelAudio
            // 
            labelAudio.AutoSize = true;
            labelAudio.Location = new Point(320, 82);
            labelAudio.Name = "labelAudio";
            labelAudio.Size = new Size(79, 15);
            labelAudio.TabIndex = 14;
            labelAudio.Text = "Source audio:";
            // 
            // comboBitrate
            // 
            comboBitrate.DropDownStyle = ComboBoxStyle.DropDownList;
            comboBitrate.Location = new Point(414, 112);
            comboBitrate.Name = "comboBitrate";
            comboBitrate.Size = new Size(300, 23);
            comboBitrate.TabIndex = 15;
            // 
            // labelBitrate
            // 
            labelBitrate.AutoSize = true;
            labelBitrate.Location = new Point(320, 115);
            labelBitrate.Name = "labelBitrate";
            labelBitrate.Size = new Size(80, 15);
            labelBitrate.TabIndex = 16;
            labelBitrate.Text = "Bitrate (kbps):";
            // 
            // comboFps
            // 
            comboFps.DropDownStyle = ComboBoxStyle.DropDownList;
            comboFps.Location = new Point(414, 148);
            comboFps.Name = "comboFps";
            comboFps.Size = new Size(300, 23);
            comboFps.TabIndex = 17;
            // 
            // labelFps
            // 
            labelFps.AutoSize = true;
            labelFps.Location = new Point(320, 148);
            labelFps.Name = "labelFps";
            labelFps.Size = new Size(88, 15);
            labelFps.TabIndex = 18;
            labelFps.Text = "FPS (images/s):";
            // 
            // gpu2Label
            // 
            gpu2Label.AutoSize = true;
            gpu2Label.Location = new Point(12, 125);
            gpu2Label.Name = "gpu2Label";
            gpu2Label.Size = new Size(75, 15);
            gpu2Label.TabIndex = 19;
            gpu2Label.Text = "GPU2: N/A";
            // 
            // Form1
            // 
            AutoScaleDimensions = new SizeF(7F, 15F);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(732, 216);
            Controls.Add(labelBitrate);
            Controls.Add(comboBitrate);
            Controls.Add(labelFps);
            Controls.Add(comboFps);
            Controls.Add(labelAudio);
            Controls.Add(comboAudio);
            Controls.Add(labelEncoder);
            Controls.Add(comboEncoder);
            Controls.Add(labelGpu);
            Controls.Add(comboGpu);
            Controls.Add(audioLevelLabel);
            Controls.Add(realFpsLabel);
            Controls.Add(fileSizeLabel);
            Controls.Add(ramLabel);
            Controls.Add(gpuLabel);
            Controls.Add(cpuLabel);
            Controls.Add(statusLabel);
            Controls.Add(stopButton);
            Controls.Add(startButton);
            Name = "Form1";
            Text = "Enregistreur d'écran";
            ResumeLayout(false);
            PerformLayout();
        }

        #endregion

        private System.Windows.Forms.Button startButton;
        private System.Windows.Forms.Button stopButton;
        private System.Windows.Forms.Label statusLabel;
        private System.Windows.Forms.Label cpuLabel;
        private System.Windows.Forms.Label gpuLabel;
        private System.Windows.Forms.Label ramLabel;
        private System.Windows.Forms.Label fileSizeLabel;
        private System.Windows.Forms.Label realFpsLabel;
        private System.Windows.Forms.Label audioLevelLabel;
        private System.Windows.Forms.ComboBox comboGpu;
        private System.Windows.Forms.Label labelGpu;
        private System.Windows.Forms.ComboBox comboEncoder;
        private System.Windows.Forms.Label labelEncoder;
        private System.Windows.Forms.ComboBox comboAudio;
        private System.Windows.Forms.Label labelAudio;
        private System.Windows.Forms.ComboBox comboBitrate;
        private System.Windows.Forms.Label labelBitrate;
        private System.Windows.Forms.ComboBox comboFps;
        private System.Windows.Forms.Label labelFps;
        private System.Windows.Forms.Label gpu2Label;
    }
}
