W="$1"; N=$W/pneuma; cd $N
RIPIENO_CARTELLA_LAVORO="$W/lavoro" timeout 220 /e/ripieno-dev/src/Ripieno.Avalonia/bin/Release/net10.0/Ripieno.exe --filma "$N/midi.mp4" "E:/Organi Ripieno/BureaChurchExtended.ripienoCache" "$N/brano/Bach, Herzlich thut mich verlangen BWV 727.cantoRipieno" "$N/guida.json" --memoria "0:Subbas 16,1:Principal 8,1:Oktava 4,2:Geigen Principal 8,2:Principal 2" --lingua en --mouse-grande > film.log 2>&1; echo "exit $?"; tail -1 film.log
IN=3.5
s(){ grep -P "\tpasso $1\$" midi.txt | cut -f1; }
END=$(ffprobe -v error -show_entries format=duration -of csv=p=0 midi.muto.mp4 | tr -d '\r')
ass(){ awk "BEGIN{t=$1; printf \"0:%02d:%05.2f\", int(t/60), t-60*int(t/60)}"; }
{ printf '[Script Info]\nPlayResX: 1920\nPlayResY: 1080\n[V4+ Styles]\nFormat: Name, Fontname, Fontsize, PrimaryColour, BackColour, OutlineColour, BorderStyle, Outline, Shadow, Alignment, MarginV\nStyle: D,Segoe UI,46,&H00FFFFFF,&H00101010,&H00101010,3,14,0,8,64\nStyle: T,Georgia,64,&H00B8DDF0,&H00101010,&H00101010,1,0,0,5,0\n[Events]\nFormat: Layer, Start, End, Style, Text\n'
echo "Dialogue: 0,0:00:00.30,$(ass $IN),T,Volumes and couplers by MIDI\N{\fs38\c&HFFFFFF&}Ripieno, next version"
c(){ if [ "$2" = fine ]; then e=$END; else e=$(s $2); fi; echo "Dialogue: 0,$(ass $(awk "BEGIN{print $(s $1)+$IN}")),$(ass $(awk "BEGIN{print $e+$IN-0.05}")),D,$3"; }
c 2 5 '1. General volume: Organ settings › Manuals'
c 5 6 'Press “Connect shoe”'
c 6 8 'Move your shoe, then “Use this”'
c 8 9 'The shoe closes. The dB you set do not change'
c 9 10 'Fully closed: silence, as with the Master shoe in GrandOrgue'
c 10 11 'Open again: back to the volume you set'
c 11 12 '2. Volume of one manual: “Connect shoe” beside the Huvudverk'
c 12 14 'Another shoe, and “Use this”'
c 14 16 'Only the Huvudverk goes silent: the pedal keeps playing'
c 16 17 'Open again'
c 18 19 '3. Couplers: right-click II/I in the bar'
c 19 21 'Press the button on your console, then “Use this”'
c 21 22 'The button switches the coupler on'
c 22 23 'Off'
c 23 fine 'And on again'
echo "Dialogue: 0,$(ass $(awk "BEGIN{print $END+$IN+0.3}")),$(ass $(awk "BEGIN{print $END+$IN+7}")),T,{\fs38\c&HFFFFFF&}The MIDI messages in this video are simulated\N\NOrgan: Bureå. Samples by Lars Palo, CC BY-SA 2.5 Sweden\NMusic: J. S. Bach, Herzlich tut mich verlangen, BWV 727\NMIDI: The Mutopia Project, public domain\N\NThis video: CC BY-SA 2.5 Sweden"; } > d.ass
G=$(ffmpeg -hide_banner -nostats -i midi.wav -af volumedetect -f null - 2>&1 | grep -oE 'max_volume: -?[0-9.]+' | awk '{print -$2-1.5}')
echo "alzato di $G dB, senza limitatore"
ffmpeg -v error -y -i midi.muto.mp4 -i midi.wav -filter_complex "[0:v]tpad=start_duration=$IN:stop_duration=7:color=0x14110d,ass=d.ass[v];[1:a]atrim=0:$END,afade=t=out:st=$(awk "BEGIN{print $END-2}"):d=2,volume=${G}dB,adelay=3500:all=1,apad=pad_dur=7[a]" -map "[v]" -map "[a]" -c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p -movflags +faststart -c:a aac -b:a 256k -shortest out.mp4
ffprobe -v error -show_entries format=duration,size -of csv=p=0 out.mp4
lv(){ ffmpeg -hide_banner -nostats -ss $(awk "BEGIN{print $(s $1)+$2}") -t 1.2 -i midi.wav -af volumedetect -f null - 2>&1 | grep -oE 'mean_volume: .*' | sed "s/^/$3: /"; }
lv 7 0.5 "generale aperta"; lv 9 0.9 "generale chiusa"; lv 11 0.3 "riaperta"; lv 15 1.5 "Huvudverk chiuso"; lv 17 1 "riaperto"
i=0; for t in 1.5 $(for n in 6 8 9 15 19 21; do awk "BEGIN{print $(s $n)+$IN+1.4}"; done) $(awk "BEGIN{print $END+$IN+3}"); do i=$((i+1)); ffmpeg -v error -y -ss $t -i out.mp4 -frames:v 1 -vf scale=960:-1 q$i.png; done
ffmpeg -v error -y -i q1.png -i q2.png -i q3.png -i q4.png -i q5.png -i q6.png -i q7.png -i q8.png -filter_complex "[0][1]hstack[a];[2][3]hstack[b];[4][5]hstack[c];[6][7]hstack[d];[a][b][c][d]vstack=inputs=4" s.png
