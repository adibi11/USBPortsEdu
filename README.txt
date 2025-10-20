This program is meant to send AT commands to a connected port.

Usage:
1. Connect a device to your computer via a serial port (e.g., COM3, /dev/ttyUSB0).
2. Run the program, verify that your COM is provided. 
3. The program will run a test sequence of AT commands to the connected device.
4. Send your desired AT commands through the console input.

You can use also the commented functions to test which registers is availble on your device. You can also test with different baud rates by changing the parameter in the Serial constructor.
aand also check with different handshake options.